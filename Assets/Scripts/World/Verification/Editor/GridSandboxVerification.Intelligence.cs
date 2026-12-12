using System;
using System.Collections;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Contracts.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool IntelligenceOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_INTELLIGENCE") == "1";
        private static IEnumerable CaptureIntelligence()
        {
            var knowledge = new IntelligenceKnowledgeTests();
            var results = new System.Collections.Generic.List<string>();
            foreach (var check in new Action[] {
                InformationOfficeTests.Verify,
                AuditResidentRulesTests.ResidentServiceLookupSeesNewBedsAndLiveHazardsAfterReload,
                () => AuditResidentRulesTests.ResidentAndCustomerUseOnlyTheRemainingSleepTime(false),
                knowledge.Receive_DuplicateReceiptAndRelays_PreserveIndependentSourceCount,
                knowledge.Forecast_IndependentDisjointWindows_PreservesConflictAndExpiry,
                knowledge.Discovery_InitialAreaAndExplicitSite_KeepTravelDistinctFromReportedSites,
                knowledge.Checkpoint_JsonRoundtripAndInvalidRestore_PreserveClockKnowledgeAndReceiptIds,
                knowledge.Receive_FutureReceiptAndUnknownCell_RejectWithoutMutation,
                knowledge.LegacyWorld_DisablesAcquisitionAndPreservesExistingSiteVisibility,
                RaidPlanContractTests.PreparationSurvivesReloadAndKeepsCommerceOpenUntilApproach,
                () => RaidPlanContractTests.InvalidPreparationDoesNotCreateAPlan(-1),
                () => RaidPlanContractTests.InvalidPreparationDoesNotCreateAPlan(double.NaN),
                () => RaidPlanContractTests.InvalidPreparationDoesNotCreateAPlan(double.PositiveInfinity),
                InformationGameTests.LegacyWorldRejectsReconnaissanceBeforeDeparture,
                InformationGameTests.MerchantPurchaseUsesActualRevenueAndCannotChargeTwice,
                InformationGameTests.PrisonerCanOnlyReportTheCapturedMission })
            {
                try { check(); results.Add("PASS " + check.Method.Name); }
                catch (Exception error) { results.Add("FAIL " + check.Method.Name + " " + error); }
            }
            File.WriteAllLines(EvidencePath("information-checks.txt"),results);
            Assert.That(results.TrueForAll(r => r.StartsWith("PASS ")),Is.True,string.Join("\n",results));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(),Is.True); capturedPanel.targetTexture = uiTarget;
            var output=EvidencePath("information-frames"); Directory.CreateDirectory(output);
            int frame=0;
            foreach(var scene in InformationGameTests.Frames(offered =>
            {
                var choices = host.World.Information.Offers("information:guest");
                int index = -1; for(int i=0;i<choices.Count;i++) if(choices[i].SourceId==offered.SourceId && choices[i].Subject==offered.Subject) index=i;
                Assert.That(index,Is.GreaterThanOrEqualTo(0));
                document.rootVisualElement.Q<DropdownField>("information-offer").index=index;
                SelectTool("information-request",false);
            }))
            {
                host.ReplaceWorld(scene.world,host.Coordinates);
                yield return null;
                SelectTool("world-map-open",false);
                for(int i=0;i<4;i++)yield return null;
                var panel=document.rootVisualElement.Q<Foldout>("campaign-information");
                Assert.That(panel,Is.Not.Null); panel.value=true;
                for(int i=0;i<3;i++)yield return null;
                Assert.That(document.rootVisualElement.Q<Label>("information-reports").text,Does.Not.Contain("1797693"),"Permanent map knowledge needs a readable lifetime.");
                RenderOffscreenPanels();
                var previous=RenderTexture.active;
                var texture=new Texture2D(uiTarget.width,uiTarget.height,TextureFormat.RGB24,false);
                try
                {
                    RenderTexture.active=uiTarget; texture.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0); texture.Apply();
                    File.WriteAllBytes(Path.Combine(output,(++frame).ToString("D2")+"-"+scene.moment+".png"),texture.EncodeToPNG());
                }
                finally {RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(texture);}
            }
            File.WriteAllText(EvidencePath("information-contracts.txt"),"PASS: archive 6, office 8, future raid 4, legacy reconnaissance refusal, actual purchase, actual prisoner, resident interview/cancel/reload, scout outward/reload/return.\n");
        }
    }
}
