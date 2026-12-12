using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;
using DungeonStory.World.Presentation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool ArchitectureFixesOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_ARCHITECTURE_FIXES")=="1";
        private static IEnumerable CaptureArchitectureFixes()
        {
            var checks=new List<string>();
            bool reviewFixes=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REVIEW_FIXES")=="1";
            var types=reviewFixes
                ? new[]{typeof(ReviewTravelLifecycleTests),typeof(ReviewWeaponLifetimeTests),typeof(ReviewBodyRetentionTests),
                    typeof(ReviewResidentTransitionTests),typeof(ReviewDefenseTransitionTests),typeof(ReviewProductionRestoreTests),
                    typeof(ReviewJourneyBackgroundTests),typeof(ReviewNewbornRollbackTests),typeof(ReviewCapabilityRateTests),typeof(CharacterOrdersTests),
                    typeof(TacticalControlTests),typeof(GuardDisplacementTests),typeof(RaidObjectiveContractTests),typeof(ExpeditionContractTests),
                    typeof(ReviewInformationPortTests),typeof(ReviewExecutionPortTests),typeof(ReviewBodyExecutionTests),typeof(WeaponPhysiologyMigrationTests),
                    typeof(AutomaticProductionWorldTests),typeof(ProductionRefillContractTests),typeof(FiringPositionPreferenceTests),
                    typeof(ReviewConstructionSnapshotTests),typeof(ReviewLookupAndSightTests),typeof(PerishableInventoryContractTests),
                    typeof(AuditTradeRulesTests),typeof(CaravanTradeTests),typeof(CellExpeditionTests),typeof(WorldPreservationContractTests),typeof(TravelPreservationContractTests),typeof(ShopPreservationContractTests),typeof(RestaurantContractTests),typeof(RestaurantPreservationContractTests),typeof(RaidPreservationContractTests),typeof(FacilityAuthorityTests),typeof(HaulBookingContractTests),typeof(StagedConstructionTests),typeof(MedicalOperationTests),typeof(JourneyCareContractTests),typeof(NeighborPatronTests),typeof(CultivationContractTests),typeof(GroundProductionContractTests),typeof(GroundHaulRoutingContractTests),typeof(NavigationRoutesTests),typeof(ResidentSelfCareTests),typeof(CultivationIntegrationTests),typeof(ThermalTransferContractTests),typeof(PowerDemandContractTests),typeof(CoolingIntegrationTests)}
                : new[]{typeof(PublicCapabilityPortTests),typeof(FiringPositionPreferenceTests),typeof(GuardDisplacementTests),typeof(JourneyPossessionLifecycleTests)};
            string contractFilter = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CONTRACT_TYPE");
            if (!string.IsNullOrEmpty(contractFilter))
            {
                types = Array.FindAll(types, type => type.Name == contractFilter);
                Assert.That(types.Length, Is.EqualTo(1), "Unknown or ambiguous contract type filter: " + contractFilter);
            }
            foreach(var type in types)
                Assert.That(RunWeaponPublicTests(type,checks),Is.GreaterThan(0),type.Name+" must execute actual cases.");
            if (reviewFixes && string.IsNullOrEmpty(contractFilter))
            {
                try { ShopTransactionTests.Verify(); checks.Add("PASS ShopTransactionTests.Verify (checkout/room/basket/evacuation/legacy restore)"); }
                catch (Exception e) { checks.Add("FAIL ShopTransactionTests " + e); }
                try { WorldJourneySupplyTests.ActualMixedShipmentsLoadOriginalBagsAndCareSurvivesReload(); checks.Add("PASS WorldJourneySupplyTests.ActualMixedShipmentsLoadOriginalBagsAndCareSurvivesReload"); }
                catch (Exception e) { checks.Add("FAIL WorldJourneySupplyTests " + e); }
            }
            if (string.IsNullOrEmpty(contractFilter))
            {
            try { IndividualProductionContractTests.Verify(); checks.Add("PASS IndividualProductionContractTests.Verify (SO/registration/production/cancel/restore/filters)"); }
            catch(Exception e) { checks.Add("FAIL IndividualProductionContractTests "+e); }
            try { FacilityCountedItemContractTests.Verify(); checks.Add("PASS FacilityCountedItemContractTests.Verify"); }
            catch(Exception e) { checks.Add("FAIL FacilityCountedItemContractTests "+e); }
            }
            File.WriteAllLines(EvidencePath("architecture-contracts.txt"),checks);
            Assert.That(checks.Any(s=>s.StartsWith("FAIL ")),Is.False,string.Join("\n",checks));
            foreach(var frame in CaptureTactics())yield return frame;
            var world=EquipmentWorldTests.Create();
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var tools=host.GetComponent<GridSandboxTools>();
            var camera=host.WorldCamera;var previous=camera.targetTexture;camera.targetTexture=uiTarget;
            try
            {
                for(int i=0;i<8;i++)yield return null;
                for(int pass=0;pass<2;pass++)
                {
                    var root=host.GetComponent<UIDocument>().rootVisualElement;
                    if(!root.Q("toolbar").ClassListContains("industry-active"))SelectTool("facility-panel",false);
                    for(int i=0;i<4;i++)yield return null;
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(0,0))),Is.True);
                    SelectTool("facility-inspect");
                    for(int i=0;i<8;i++)yield return null;
                    Assert.That(root.Q("body-inspector").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                    Assert.That(root.Q<Label>("body-sex").text,Does.Contain("성별"));
                    CaptureUi("character-inspector-"+pass+".png");
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(12,0))),Is.True);
                    SelectTool("facility-inspect");
                    for(int i=0;i<8;i++)yield return null;
                    Assert.That(root.Q("body-inspector").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                    var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out var failure),Is.True,failure);
                    world=restored;host.ReplaceWorld(world,host.Coordinates);
                    var procedure=root.Q<DropdownField>("medical-procedure");
                    var prison=root.Q<DropdownField>("capture-prison");
                    Assert.That(root.Query<Button>("campaign-mode-recon").ToList().Count,Is.EqualTo(1));
                    var facilityView=host.GetComponent<GridFacilityView>();
                    var batches=host.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.gameObject.name=="Layered characters").ToArray();
                    Assert.That(batches.Length,Is.GreaterThan(0));
                    facilityView.enabled=false;yield return null;
                    Assert.That(batches.All(r=>!r.gameObject.activeSelf),Is.True);
                    facilityView.enabled=true;yield return null;
                    Assert.That(batches.All(r=>r.gameObject.activeSelf),Is.True);
                    tools.enabled=false;yield return null;
                    Assert.That(procedure.formatListItemCallback,Is.Null);
                    Assert.That(procedure.formatSelectedValueCallback,Is.Null);
                    Assert.That(prison.formatListItemCallback,Is.Null);
                    Assert.That(prison.formatSelectedValueCallback,Is.Null);
                    Assert.That(root.Q<Button>("campaign-mode-recon"),Is.Null);
                    tools.enabled=true;
                    for(int i=0;i<8;i++)yield return null;
                    Assert.That(root.Query<Button>("campaign-mode-recon").ToList().Count,Is.EqualTo(1));
                    Assert.That(procedure.formatSelectedValueCallback,Is.Not.Null);
                    Assert.That(prison.formatSelectedValueCallback,Is.Not.Null);
                }
                File.WriteAllText(EvidencePath("inspector-ui.txt"),"PASS resident/facility selection, actual body labels, JSON world replacement and toolbar disable/rebind twice.\n");
            }
            finally { camera.targetTexture=previous; }
        }
    }
}
