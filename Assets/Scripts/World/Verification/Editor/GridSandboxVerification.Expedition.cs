using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Navigation;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using UnityEngine.UIElements;
using DungeonStory.Tests.WorldContracts;
using ExpeditionCase = DungeonStory.Tests.WorldContracts.ExpeditionContractTests;
using TileGrid = UnityEngine.Grid;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string ExpeditionFrames = "expedition-frames";
        private static bool AuditImprovementsOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AUDIT_IMPROVEMENTS") == "1";
        private static bool CharacterFacilityParity => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CHARACTER_FACILITY_PARITY") == "1";
        private static bool ExpeditionOnly => GuerillaContainersOnly || CapitalSupplyOnly || FortRecruitmentOnly || CampaignProgressOnly || AutomaticProductionOnly || OutfittingOnly || ArchitectureFixesOnly || TacticsOnly || CharacterOrdersOnly || WeaponEffectsOnly || WeaponOnly || EquipmentOnly || CellTravelOnly || NeighborPatronsOnly || TransfersOnly || JourneyCareOnly || TravelOnly || IntelligenceOnly || HexWorldOnly || AuditImprovementsOnly || CharacterFacilityParity ||
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EXPEDITION") == "1" ||
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAIDER_BODY") == "1";
        private static IEnumerator expeditionCapture;

        private static void BeginExpeditionCapture()
        {
            expeditionCapture = CaptureExpedition();
            phase = 853;
        }

        private static void AdvanceExpeditionCapture()
        {
            if (expeditionCapture.MoveNext()) nextFrame = Time.frameCount + (FortRecruitmentOnly || CapitalSupplyOnly || GuerillaContainersOnly ? 1 : 2);
            else if (GuerillaContainersOnly) Finish(true,"GUERILLA_CONTAINERS=PASS. Actual UI, unobserved collection, cancellation, physical identities and JSON restoration; 1x film.");
            else if (CapitalSupplyOnly) Finish(true,"CAPITAL_SUPPLY=PASS. Production, physical shipments, blockade, basic raids, cancellation, JSON restore and reopening; continuous 1x film.");
            else if (FortRecruitmentOnly) Finish(true,"FORT_RECRUITMENT=PASS. Public training/resources/cancellation/save/restore and continuous 1x film.");
            else if (CampaignProgressOnly) Finish(true,"CAMPAIGN_PLAY=PASS. Actual garrison departure, commanded fortress control, source capture, surviving outbound armies, victory and JSON restore.");
            else if (AutomaticProductionOnly) Finish(true,"AUTOMATIC_PRODUCTION=PASS. Shared refill, inventories, manual queue, buffet, resident work and JSON restoration; actual UI captures.");
            else if (OutfittingOnly) Finish(true,"OUTFITTING=PASS. Crafting, policy, pickup/wear/return, restore and bulk UI.");
            else if (ArchitectureFixesOnly) Finish(true,"ARCHITECTURE_FIXES=PASS. Lifecycle, production, capabilities, displacement, firing positions and actual UI combat/restore.");
            else if (TacticsOnly) Finish(true,"TACTICS=PASS. Draft, actual weapon/body combat, retreat/undraft, cargo and reload restore.");
            else if (CharacterOrdersOnly) Finish(true, "CHARACTER_ORDERS=PASS. Public contracts, actual resident selection/right-click menu and physical work; QHD captures.");
            else if (WeaponEffectsOnly) Finish(true, "PROJECTILE_EFFECTS=PASS. Actual gunfire mesh, ammunition authority, expiry and restore; QHD captures.");
            else if (WeaponOnly) Finish(true, "WEAPON_PLAY=PASS. Actual supply hauling, carried ammunition, shared-body ranged combat, reload and JSON restoration; QHD captures.");
            else if (EquipmentOnly) Finish(true, "EQUIPMENT_PLAY=PASS. Actual resident collection, clothing layers, UI commands and JSON restore; QHD captures.");
            else if (CellTravelOnly) Finish(true, "CELL_TRAVEL=PASS. Public coordinate/outfitting/restore/camp/site contracts and actual fog-click travel UI; QHD captures.");
            else if (MapRoutesOnly) Finish(true, "MAP_ROUTES=PASS. No automatic selection; actual UI switches a single destination route; QHD captures.");
            else if (NeighborPatronsOnly) Finish(true, "NEIGHBOR_PATRONS=PASS. Public travel/service/return and JSON restoration; actual UI screenshots.");
            else if (TransfersOnly) Finish(true, "TRANSFERS=PASS. Contracts: transfer-contracts.txt; actual UI: transfer-frames.");
            else if (TravelOnly) Finish(true, "WORLD_TRAVEL=PASS. Travel/encounter/field contracts, actual mission arrivals, body continuity, save/restore and captured UI. Performance and field trade are separate.");
            else if (JourneyCareOnly) Finish(true, "JOURNEY_CARE=PASS. Public contracts/integration: journey-care-contracts.txt; actual UI and QHD captures: journey-frames.");
            else if (IntelligenceOnly) Finish(true, "INTELLIGENCE=PASS acquisition, reservations, forecasts, exploration, save/restore and actual UI.");
            else if (HexWorldOnly) Finish(true, "HEX_WORLD_MAP=PASS generation, journey, save/restore and screenshots.");
            else if (AuditImprovementsOnly) Finish(true, "AUDIT_IMPROVEMENTS=PASS. Individual results: audit-improvements.txt");
            else if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CONTENT_COMPOSITION") == "1")
                Finish(true, "CONTENT_COMPOSITION=PASS. Individual results: content-composition.txt");
            else if (CharacterFacilityParity) Finish(true, "CHARACTER_FACILITY_PARITY=PASS. Individual results: parity.txt");
            else if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAIDER_BODY") == "1")
                Finish(true, "RAIDER_BODY=PASS. Individual results: raider-body.txt");
            else Finish(true, "EXPEDITION=PASS home and fortress dungeon tiles, incremental home floor and door rendering, fullscreen region and fortress, automatic arrival from home, siege reload, site re-entry, projected lever click, home terrain and camera restoration, patrol, quiet gate, physical withdrawal, automatic gate crossing, wounds, capture and JSON restore.");
        }

        private static IEnumerator CaptureExpedition()
        {
            if (GuerillaContainersOnly) { foreach (var step in CaptureGuerillaContainers()) yield return step; yield break; }
            if (CapitalSupplyOnly) { foreach (var step in CaptureCapitalSupply()) yield return step; yield break; }
            if (FortRecruitmentOnly) { foreach (var step in CaptureFortRecruitment()) yield return step; yield break; }
            if (CampaignProgressOnly) { foreach (var step in CaptureCampaignProgress()) yield return step; yield break; }
            if (AutomaticProductionOnly) { foreach (var step in CaptureAutomaticProduction()) yield return step; yield break; }
            if (OutfittingOnly) { foreach (var step in CaptureOutfitting()) yield return step; yield break; }
            if (ArchitectureFixesOnly) { foreach (var step in CaptureArchitectureFixes()) yield return step; yield break; }
            if (TacticsOnly) { foreach (var step in CaptureTactics()) yield return step; yield break; }
            if (CharacterOrdersOnly) { foreach (var step in CaptureCharacterOrders()) yield return step; yield break; }
            if (WeaponEffectsOnly) { foreach (var step in CaptureWeaponEffects()) yield return step; yield break; }
            if (WeaponOnly) { foreach (var step in CaptureWeapons()) yield return step; yield break; }
            if (EquipmentOnly) { foreach (var step in CaptureEquipment()) yield return step; yield break; }
            if (CellTravelOnly) { foreach (var step in CaptureCellTravel()) yield return step; yield break; }
            if (NeighborPatronsOnly) { foreach (var step in CaptureNeighborPatrons()) yield return step; yield break; }
            if (TransfersOnly) { foreach (var step in CaptureTransfers()) yield return step; yield break; }
            if (JourneyCareOnly) { foreach (var step in CaptureJourneyCare()) yield return step; yield break; }
            if (TravelOnly) { foreach (var step in CaptureTravel()) yield return step; yield break; }
            if (IntelligenceOnly) { foreach (var step in CaptureIntelligence()) yield return step; yield break; }
            if (HexWorldOnly)
            {
                foreach (var step in CaptureHexWorld()) yield return step;
                yield break;
            }
            if (AuditImprovementsOnly)
            {
                ProfileFortLayoutCost();
                var results = new List<string>();
                bool passed = true;
                foreach (var check in new System.Action[]
                {
                    EnvironmentCapabilityTests.Verify,
                    HaulBookingContractTests.FirstPickupRejectionReleasesDestination,
                    () => HaulBookingContractTests.RejectedSecondRestoreLineReleasesAllClaims(false),
                    () => HaulBookingContractTests.RejectedSecondRestoreLineReleasesAllClaims(true),
                    HaulBookingContractTests.RestoredCargoKeepsOnlyItsDestinationClaims,
                    RestockBeltTests.Verify,
                    MedicalOperationTests.Verify,
                    ResidentPersistenceTests.Verify,
                    ResidentSelfCareTests.Verify,
                    AuditCoreRulesTests.Verify,
                    AuditResidentRulesTests.Verify,
                    AuditResidentQueryTests.Verify,
                    AuditMedicalRulesTests.Verify,
                    AuditTradeRulesTests.Verify,
                    AuditFreeDiningTests.Verify,
                    FacilityServiceAddressTests.Verify,
                    FacilityLifecycleContractTests.Verify,
                    FacilityCountedItemContractTests.Verify,
                    FacilityServiceEligibilityTests.Verify,
                    StagedConstructionTests.Verify,
                    ResearchPowerParityTests.Verify,
                    () => PrisonOperatingEmissionTests.OperatingTimeSurvivesEnvironmentSubsteps("prison"),
                    () => PrisonOperatingEmissionTests.OperatingTimeSurvivesEnvironmentSubsteps("research"),
                    () => PrisonOperatingEmissionTests.OperatingTimeSurvivesEnvironmentSubsteps("cooking"),
                    () => PrisonOperatingEmissionTests.OperatingTimeSurvivesEnvironmentSubsteps("prison-research"),
                    CaravanTradeTests.PartialShipmentSettlesOnceAndPurchasedOreReachesStorage,
                    ExpeditionCase.ScoutsOpenGateAndAnotherCompanyTakesFort,
                    ExpeditionCase.DirectOrdersTakeFortAndPreserveCaptureAfterReload,
                    GuardLifeTests.PatrollerEatsReturnsToDutyAndReturnsInCustodyWithTheSameInjuries,
                    RaidObjectiveContractTests.ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit,
                    WorldPublicContractTests.SiteNotificationsFollowCommitAndReentrantRemovalInFifoOrder
                })
                {
                    try { check(); results.Add("PASS " + check.Method.DeclaringType.Name + "." + check.Method.Name); }
                    catch (System.Exception error) { passed = false; results.Add("FAIL " + check.Method.Name + " " + error); }
                    File.WriteAllLines(EvidencePath("audit-improvements.txt"), results);
                    yield return null;
                }
                if (!passed) throw new System.InvalidOperationException(string.Join("\n", results));
                yield break;
            }
            if (CharacterFacilityParity || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAIDER_BODY") == "1")
            {
                var cases = CharacterFacilityParity ? new System.Action[]
                {
                    RaidObjectiveContractTests.DownedCustomerIsCarriedOutBeforeTheRaidAcrossReload,
                    RaidObjectiveContractTests.ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit,
                    FortGuardPostContractTests.SharedBedHasOneClaimAcrossReloadAndPassesToWaitingGuard,
                    PipeSortingContractTests.AuthoredPipeSorterRoutesBothRotatedExitsAndRejectsInvalidBranches,
                    ResearchPowerParityTests.ResearchOperatingTimeUsesAcceptedWorkAndPreservesPoweredClaims,
                    FamilyEvacuationLearningTests.Verify,
                    () => CustomerRestContractTests.SleepSupplyIsReservedAndConsumedOnceAcrossReload(false),
                    () => CustomerRestContractTests.SleepSupplyIsReservedAndConsumedOnceAcrossReload(true),
                    KitchenPowerTests.AutomaticCookSkipsUnpoweredBuffetAndResumesItsReservedBatchOnce,
                    RoomShopTests.SplittingATwoShelfBasketSettlesEachRoomsGoodsOnce,
                    RoomShopTests.SplittingDuringPaymentRedirectsTheShopperToTheSellingRoom,
                    ProductionStockTests.ImmediateAndReservedExchangesApplyTheSameStockAndSingleNotification,
                    () => ResearchContractTests.SavedStationClaimsRequireOneActiveMatchingDuty(DungeonStory.World.Residents.ResidentWorkKinds.Research),
                    () => ResearchContractTests.SavedStationClaimsRequireOneActiveMatchingDuty(DungeonStory.World.Residents.ResidentWorkKinds.Production),
                    ResidentAffairTests.Verify,
                    ResidentRumorTests.OnlyWitnessesKnowUntilAConversationFinishes,
                    ExpeditionCase.SolidShellEntryKeepsWallAndExteriorApproachRemainsTraversable,
                    ExpeditionCase.ScoutsOpenGateAndAnotherCompanyTakesFort,
                    () => ProductionIncomingSpaceTests.IncomingDeliveryBlocksPositiveGrowthInContinuousAndOrderedModes(false),
                    () => ProductionIncomingSpaceTests.IncomingDeliveryBlocksPositiveGrowthInContinuousAndOrderedModes(true),
                    SleepSelectionContractTests.HigherScoringSleepWinsForResidentAndGuardAfterDefinitionReorder,
                    CustomerRestContractTests.OpenRoleActionExecutesOfferedHandlerWithoutEnumRegistration,
                    CustomerRestContractTests.CustomerReachesClaimsAndResumesSleepingFacilityAcrossReload,
                    CustomerRestContractTests.CustomerSkipsUnreachableSleepingFacilityAndReleasesRemovedBed,
                    KitchenPowerTests.BuffetWaitsForPowerAndResumesItsReservedBatchAfterReload,
                    () => RestaurantFluidTests.PipedMealReservesAndConsumesWaterOnceAcrossReload(false),
                    () => RestaurantFluidTests.PipedMealReservesAndConsumesWaterOnceAcrossReload(true),
                    RestaurantFluidTests.CancellingUnpreparedMealReleasesPipedWaterAfterReload,
                    RestaurantFluidTests.BuffetCancellationAndResumePreservePipedWaterAcrossReload,
                    PrisonOperatingEmissionTests.LaborEmitsOnlyForAcceptedWorkAndStopsWithoutBacklog,
                    PrisonOperatingEmissionTests.CaptiveNeedsAdvanceThroughWaitingWorkAndReload,
                    TraversalProgressTests.CachedDurationCannotBypassANewlyBlockedBoundary,
                    TraversalProgressTests.PartialStepAndArrivalPreserveTheRemainingTimeBudget,
                    TraversalProgressTests.AStoppedActorKeepsItsProgressAndTimeBudget,
                    ProductionOrderTests.UnattendedKilnChangesFromContinuousToOrderedProduction,
                    ExpeditionActorParityTests.DifferentLegWoundsKeepDifferentExpeditionWalkingRates,
                    ExpeditionActorParityTests.AwayNeedsAdvanceOnceAcrossReloadAndReturn,
                    ExpeditionActorParityTests.SleepingGuardDoesNotPayWorkingDrain,
                    () => ServingParityTests.RaiderAppliesTheUrgentMatchingActivity(false),
                    () => ServingParityTests.RaiderAppliesTheUrgentMatchingActivity(true),
                    ServingParityTests.DiningKeepsTheSelectedEffectAcrossDelayAndReload,
                    ServingParityTests.UnsupportedMenuDoesNotReserveFoodOrSell,
                    ServingParityTests.FailedMealReturnsThePreparedDishWithoutPayment,
                    ResidentRestaurantTests.ResidentChoosesShortestAccessibleTableRoute,
                    GateAndPlunderCompositionTests.TwoGateSitesRestoreOnlyTheWorkedGateAndItsEntrance,
                    ResearchPowerParityTests.PoweredBenchesPauseResumeAndRestoreWithoutStaleRates,
                    ResearchContractTests.ResearchersHandOffAndUnlockRealConstructionAndProduction,
                    ResidentRestaurantTests.Verify,
                    RestaurantContractTests.Verify
                } : new System.Action[]
                {
                    LocalCombatInjuryTests.Verify,
                    CharacterRecruitmentTests.BodylessRaiderKeepsItsRoleWithoutSyntheticWounds,
                    CaptivityContractTests.WoundedRaiderWalksInCustodyAndWaitsAtABlockedRouteAcrossReload,
                    DefenseContractTests.CompletedTowerSelectsNearestAndPreservesWoundsAndCooldown,
                    DefenseContractTests.BurstHitsTheLeadingGroupAndKeepsDownedInvaders,
                    DefenseAreaContractTests.Verify,
                    RaidObjectiveContractTests.LootTravelsInTheRaidersBagAndCanBeRecovered,
                    RaidObjectiveContractTests.DowningKeepsLootUntilGroundSpaceIsAvailable,
                    RaidObjectiveContractTests.ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit,
                    ResidentPhysiologyTests.WoundsAccumulateWithoutReapplyingLegacyDamageAtCapture
                };
                var results = new List<string>();
                bool passed = true;
                foreach (var check in cases)
                {
                    try { check(); results.Add("PASS " + check.Method.DeclaringType.Name + "." + check.Method.Name); }
                    catch (System.Exception ex) { passed = false; results.Add("FAIL " + check.Method.Name + " " + ex); }
                    File.WriteAllLines(EvidencePath(CharacterFacilityParity ? "parity.txt" : "raider-body.txt"), results);
                    yield return null;
                }
                if (!passed) throw new System.InvalidOperationException(string.Join("\n", results));
                yield break;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CONTENT_COMPOSITION") == "1")
            {
                var appearance = new WorldAppearanceContractTests();
                var cases = new System.Action[]
                {
                    FacilityCompositionTests.BuffetEmitsHeatOnlyWhileActualCookingAdvances,
                    FacilityCompositionTests.ResearchUnlocksKitchenRecipesAndRestoresAlreadyReservedBatches,
                    FacilityCompositionTests.ShelfAndCheckoutShareStockButRestoreIndependentServiceAddresses,
                    FacilityCompositionTests.ShelfAndDiningSeatsKeepOneSeatOwnerAcrossReload,
                    FortGuardPostContractTests.TwoPatrolsUseIndependentClocksAndResumeAfterReload,
                    FortGuardPostContractTests.AuthoredGuardRestRecoversOnlyAtBedThenReturnsToPatrol,
                    GateAndPlunderCompositionTests.TwoGateSitesRestoreOnlyTheWorkedGateAndItsEntrance,
                    GateAndPlunderCompositionTests.SecondWarehouseFillsTheRemainingBagAfterReload,
                    RaidObjectiveContractTests.LootTravelsInTheRaidersBagAndCanBeRecovered,
                    appearance.NewItemAndHarvestIdentityUseAuthoredSharedProfile,
                    appearance.SelectedPaletteOwnsStairSlicesAndFootprintAtActualCellRatio,
                    appearance.DecorationAtStairArtworkEdgePassesAndOverlapIsRejected,
                    appearance.ExistingTreeRockAndFluidProfilesRemainAuthored,
                    appearance.InvalidExplicitPaletteIsRejectedWithoutUsingDefault,
                    ExpeditionCase.GuardWoundsSurviveWithdrawalAndReload
                };
                var results = new List<string>();
                bool passed = true;
                foreach (var check in cases)
                {
                    try { check(); results.Add("PASS " + check.Method.DeclaringType.Name + "." + check.Method.Name); }
                    catch (System.Exception ex) { passed = false; results.Add("FAIL " + check.Method.Name + " " + ex); }
                    File.WriteAllLines(EvidencePath("content-composition.txt"), results);
                    yield return null;
                }
                if (!passed) throw new System.InvalidOperationException(string.Join("\n", results));
                yield break;
            }
            ExpeditionCase.SolidShellEntryKeepsWallAndExteriorApproachRemainsTraversable();
            ExpeditionCase.PreviousFortressLayoutRestoresPartyOnItsCorrespondingFloor();
            ExpeditionCase.GuardWoundsSurviveWithdrawalAndReload();
            Directory.CreateDirectory(EvidencePath(ExpeditionFrames));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            var root = document.rootVisualElement;
            capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera;
            var previousCameraTarget = camera.targetTexture;
            camera.targetTexture = uiTarget;
            Assert.That(capturedPanel.clearColor, Is.False, "HUD must preserve the world camera color.");
            var rows = new List<string> { "frame\tmoment\tphase\tmode\tgate\talarm\tpatrol\tfacing\tsight\tobjective\ttravel\tparty\twounded\thome\tcaptured\tassignments\tlowerGuard\tupperGuard" };
            var layer = root.Q("campaign-layer");
            var chart = layer.Q("campaign-chart");
            var sidebar = layer.Q("campaign-sidebar");
            var viewport = layer.Q("campaign-fortress-viewport");
            Assert.That(chart, Is.Not.Null);
            Assert.That(sidebar, Is.Not.Null);
            Assert.That(viewport, Is.Not.Null);
            var homePosition = camera.transform.position;
            var homeRotation = camera.transform.rotation;
            var homeSize = camera.orthographicSize;
            var homeRect = camera.rect;
            var savedDoor = new BoundaryCoord(10, 0, BoundaryAxis.Vertical);
            var hallAsset = AssetDatabase.LoadAssetAtPath<Tile>("Assets/Images/Using/Palette/Hallway_1.asset");
            var floorAsset = AssetDatabase.LoadAssetAtPath<TileBase>("Assets/Images/Using/Palette/sprite3 1_7.asset");
            Assert.That(hallAsset != null && floorAsset != null, Is.True);
            Rect? doorInk = null;
            bool directMain = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EXPEDITION_DIRECT") == "1";
            bool combat = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EXPEDITION_COMBAT") == "1";
            yield return null;
            foreach (var step in VerifyHomeEdits()) yield return step;
            foreach (var step in VerifyWallpaper()) yield return step;
            foreach (var step in VerifyHomeStairs()) yield return step;
            int frame = 0;
            var scenario = combat ? ExpeditionCase.BattleFrames(Depart, Deploy) :
                ExpeditionCase.Frames(Depart, Deploy, () => Click("campaign-withdraw"),
                    directMain ? ExpeditionMode.Direct : ExpeditionMode.Automatic);
            foreach (var (world, moment) in scenario)
            {
                bool replaced = !ReferenceEquals(world, host.World);
                if (moment == "scout-return")
                {
                    // The fixture has completed the actual walk to the exit in the currently bound world.
                    foreach (var step in WaitForCampaignHud()) yield return step;
                    CheckRegion();
                }
                if (replaced)
                {
                    if (moment == "sneak-restored") CheckHome();
                    host.ReplaceWorld(world, host.Coordinates);
                    host.SetSimulationSpeed(0);
                    yield return null;
                    if (moment is "scout-map" or "battle-map") SetEdge(savedDoor, BoundaryKind.OpenDoor);
                    else Assert.That(world.Grid.GetBoundary(savedDoor).Kind, Is.EqualTo(BoundaryKind.OpenDoor),
                        "Reloading an expedition must preserve the home dungeon door.");
                }
                var campaign = world.Campaign;
                if (replaced && campaign.Phase != ExpeditionPhase.Siege && !layer.ClassListContains("is-open"))
                {
                    if (moment is "scout-map" or "battle-map")
                    {
                        homePosition = camera.transform.position;
                        homeRotation = camera.transform.rotation;
                        homeSize = camera.orthographicSize;
                        homeRect = camera.rect;
                    }
                    SelectTool("world-map-open", false);
                    yield return null;
                }
                foreach (var step in WaitForCampaignHud()) yield return step;
                bool siege = campaign.Phase == ExpeditionPhase.Siege;
                var fortView = siege ? CheckFortress() : null;
                if (!siege) CheckRegion();
                Assert.That(layer.Q<Label>("campaign-phase").text, Is.Not.Null.And.Not.Empty);
                if (moment is "scout-map" or "main-map" or "battle-map")
                {
                    Click("campaign-fort-" + ExpeditionCase.Fort);
                    bool automatic = moment == "main-map" && !directMain;
                    Click(automatic ? "campaign-mode-auto" : "campaign-mode-direct");
                    foreach (string id in moment is "main-map" or "battle-map" ? ExpeditionCase.AssaultCompany : ExpeditionCase.ScoutCompany)
                        Click("campaign-resident-" + id);
                    yield return null;
                    Assert.That(layer.Q<Button>("campaign-depart").enabledInHierarchy, Is.True);
                }
                if (moment == "scout-siege")
                {
                    Click("campaign-close");
                    foreach (var step in WaitForCampaignHud()) yield return step;
                    CheckHome();
                    CaptureExpeditionFrame("home-restored", null);
                    SelectTool("world-map-open", false);
                    yield return null;
                    CheckRegion();
                    var enter = layer.Q<Button>("campaign-enter-site");
                    Assert.That(enter, Is.Not.Null);
                    Assert.That(enter.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                    Click(enter.name);
                    yield return null;
                    fortView = CheckFortress();
                    Assert.That(layer.Q<Button>("campaign-entry-" + ExpeditionCase.Gate).enabledInHierarchy, Is.False);
                    Click("campaign-order-quiet");
                    Click("campaign-entry-" + ExpeditionCase.Upper);
                    foreach (string id in ExpeditionCase.ScoutCompany) Click("campaign-resident-" + id);
                    yield return null;
                    Assert.That(layer.Q<Button>("campaign-deploy").enabledInHierarchy, Is.True);
                }
                if (moment == "scout-outbound")
                {
                    Click("campaign-close");
                    foreach (var step in WaitForCampaignHud()) yield return step;
                    CheckHome();
                }
                if (moment == "main-siege")
                {
                    Click("campaign-entry-" + ExpeditionCase.Gate);
                    Click("campaign-order-assault");
                    foreach (string id in ExpeditionCase.AssaultCompany) Click("campaign-resident-" + id);
                    yield return null;
                    Assert.That(layer.Q<Button>("campaign-deploy").enabledInHierarchy, Is.True);
                    Assert.That(campaign.Mode, Is.EqualTo(ExpeditionMode.Direct));
                }
                if (moment is "battle-upper-ready" or "battle-lower-ready")
                {
                    bool upper = moment == "battle-upper-ready";
                    Click("campaign-entry-" + (upper ? ExpeditionCase.Upper : ExpeditionCase.Lower));
                    Click("campaign-order-assault");
                    var company = ExpeditionCase.AssaultCompany;
                    foreach (string id in upper ? new[] { company[1] } : new[] { company[0], company[2] })
                        Click("campaign-resident-" + id);
                    yield return null;
                    Assert.That(layer.Q<Button>("campaign-deploy").enabledInHierarchy, Is.True);
                }
                if (combat && siege)
                {
                    var guards = fortView.transform.Find("Garrison").GetComponentsInChildren<SpriteRenderer>();
                    foreach (var guard in campaign.Guards)
                    {
                        var renderer = guards.Single(r => r.name == (guard.IsPatrol ? "Patrol" : guard.EntryId));
                        Assert.That(renderer.enabled, Is.EqualTo(!guard.Recruited), guard.Id);
                        if (renderer.enabled && guard.Down)
                            Assert.That(Quaternion.Angle(renderer.transform.localRotation, Quaternion.identity),
                                Is.GreaterThan(45), guard.Id);
                    }
                }
                if (moment == "scout-siege" || moment == "gate-inside") CheckFortressDoor(fortView, campaign.GateOpen);
                if (moment == "lever")
                {
                    var layout = campaign.Forts.Single(f => f.Id == campaign.FortId).Layout;
                    CheckFortressStructure(fortView, layout, campaign.BattlefieldGrid);
                    var party = fortView.transform.Find("Party").GetComponentsInChildren<SpriteRenderer>();
                    foreach (var member in campaign.Members)
                    {
                        var actor = party.Single(r => r.enabled && r.name == member.Id);
                        Assert.That(member.Cell, Is.EqualTo(layout.Lever));
                        Assert.That(host.Coordinates.WorldToCell(actor.bounds.center), Is.EqualTo(layout.Lever), member.Id);
                    }
                    CaptureExpeditionFrame("fortress-at-lever", fortView, saveCamera: true);
                }
                CaptureExpeditionFrame((++frame).ToString("D2"), fortView, moment == "scout-siege" || moment == "gate-inside");
                string assignments = string.Join("   ", campaign.Members.Select(m =>
                    $"{m.Id} {m.Cell}{(m.WaitingForPatrol ? " 대기" : "")}{(m.CrossedGate ? " 통과" : "")}{(m.Wounded ? " 부상" : "")}"));
                rows.Add(string.Join("\t", frame, moment, campaign.Phase, campaign.Mode, campaign.IsGateOpen(ExpeditionCase.Fort),
                    campaign.AlarmRaised, campaign.PatrolCell, campaign.PatrolFacing, campaign.PatrolSight,
                    Number(campaign.ObjectiveProgress), Number(campaign.TravelRemaining), campaign.Members.Count,
                    campaign.Members.Count(m => m.Wounded), world.Residents.EnrolledResidents.Count,
                    campaign.IsCaptured(ExpeditionCase.Fort), assignments,
                    Number(campaign.GuardRemaining(ExpeditionCase.Lower)), Number(campaign.GuardRemaining(ExpeditionCase.Upper))));
                if (moment == "patrol-wait")
                {
                    // Loading the next save must enter the active siege even though the player is viewing home.
                    Click("campaign-close");
                    foreach (var step in WaitForCampaignHud()) yield return step;
                    CheckHome();
                }
            }
            File.WriteAllLines(EvidencePath(Path.Combine(ExpeditionFrames, "frames.tsv")), rows);
            SelectTool("campaign-close", false);
            yield return null;
            CheckHome();
            CheckSavedHomeDoor();
            camera.targetTexture = previousCameraTarget;

            TileGrid HomeTiles()
            {
                var home = host.transform.Find("Home Dungeon");
                Assert.That(home, Is.Not.Null, "The home GridView must own its dungeon terrain.");
                return home.GetComponentInChildren<Tilemap>(true).layoutGrid;
            }

            void SetEdge(BoundaryCoord edge, BoundaryKind kind) =>
                Assert.That(host.World.TryChangeBoundary(edge, new CellBoundary(kind), out _, out var failure), Is.True,
                    $"Home boundary ({edge.X},{edge.Y}) {edge.Axis} → {kind}: {failure}");

            (Sprite sprite, Matrix4x4 matrix) DoorAt(TileGrid grid, BoundaryCoord edge)
            {
                var map = grid.GetComponentsInChildren<Tilemap>().Single(m => m.name == "Doors");
                var key = new Vector3Int(edge.X, edge.Y * 3, 0);
                var tileSprite = map.GetSprite(key);
                if (tileSprite)
                {
                    var renderer = map.GetComponent<TilemapRenderer>();
                    Assert.That(renderer.enabled && !renderer.forceRenderingOff, Is.True);
                    doorInk ??= OpaqueSpriteRect(tileSprite);
                    var matrix = TileInGrid(grid, map, key);
                    var foot = matrix.MultiplyPoint3x4(new Vector3(doorInk.Value.center.x, doorInk.Value.yMin, 0));
                    var expectedFoot = grid.CellToLocal(key);
                    Assert.That(Mathf.Abs(expectedFoot.x - foot.x), Is.LessThan(host.Coordinates.CellWidth * .55f));
                    Assert.That(Mathf.Abs(expectedFoot.y - foot.y), Is.LessThan(host.Coordinates.CellHeight * .1f));
                    return (tileSprite, matrix);
                }
                var hinge = grid.CellToWorld(new Vector3Int(edge.X, edge.Y * 3, 0));
                var expected = grid.transform.InverseTransformPoint(hinge);
                var standalone = grid.GetComponentsInChildren<SpriteRenderer>().SingleOrDefault(renderer =>
                {
                    if (renderer.name != "Door" || !renderer.enabled) return false;
                    doorInk ??= OpaqueSpriteRect(renderer.sprite);
                    var ink = doorInk.Value;
                    var foot = grid.transform.InverseTransformPoint(renderer.transform.TransformPoint(new Vector3(ink.center.x, ink.yMin, 0)));
                    return Mathf.Abs(expected.x - foot.x) < host.Coordinates.CellWidth * .55f &&
                        Mathf.Abs(expected.y - foot.y) < host.Coordinates.CellHeight * .1f;
                });
                return standalone ? (standalone.sprite, grid.transform.worldToLocalMatrix * standalone.transform.localToWorldMatrix) : default;
            }

            void CheckSavedHomeDoor()
            {
                var grid = HomeTiles();
                var ground = grid.GetComponentsInChildren<Tilemap>().Single(m => m.name == "Ground");
                Assert.That(ground.GetTile(new Vector3Int(savedDoor.X, 0, 0)), Is.EqualTo(floorAsset));
                var door = DoorAt(grid, savedDoor);
                Assert.That(door.sprite, Is.Not.Null, "The saved home door must return with its dungeon tiles.");
                Assert.That(Quaternion.Angle(door.matrix.rotation, Quaternion.identity), Is.EqualTo(70f).Within(.1f));
            }

            void CheckFortressDoor(TileGrid grid, bool opened)
            {
                var campaign = host.World.Campaign;
                var layout = campaign.Forts.Single(f => f.Id == campaign.FortId).Layout;
                var edge = new BoundaryCoord(Mathf.Max(layout.GateOutside.X, layout.GateInside.X),
                    layout.GateInside.Y, BoundaryAxis.Vertical);
                var door = DoorAt(grid, edge);
                Assert.That(door.sprite, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(door.sprite), Is.EqualTo("Assets/Images/Pixel2DCastle1.1/env_objects.png"));
                Assert.That(Quaternion.Angle(door.matrix.rotation, Quaternion.identity),
                    Is.EqualTo(opened ? 70f : 0f).Within(.1f), "The fortress gate must reflect its actual grid boundary.");
                if (!opened)
                {
                    var ink = doorInk.Value;
                    var worldMatrix = grid.transform.localToWorldMatrix * door.matrix;
                    var width = worldMatrix.MultiplyVector(Vector3.right * ink.width).magnitude;
                    var height = worldMatrix.MultiplyVector(Vector3.up * ink.height).magnitude;
                    Assert.That(width / height, Is.EqualTo(ink.width / ink.height).Within(.025f),
                        "The closed gate's visible pixels must retain the source sprite aspect ratio.");
                }
            }

            IEnumerable VerifyHomeEdits()
            {
                var home = HomeTiles();
                var maps = home.GetComponentsInChildren<Tilemap>();
                var hall = maps.Single(m => m.name == "Hallway");
                var ground = maps.Single(m => m.name == "Ground");
                var center = host.Coordinates.WorldToCell(camera.ViewportToWorldPoint(new Vector3(.5f, .5f,
                    Vector3.Dot(host.Coordinates.Origin - camera.transform.position, camera.transform.forward))));
                int x = Mathf.Clamp(center.X, 2, host.World.Grid.Width - 3);
                int y = Mathf.Clamp(center.Y, 1, host.World.Grid.Height - 1);
                var floor = new BoundaryCoord(x, y, BoundaryAxis.Horizontal);
                var doorEdge = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                var physical = new Vector3Int(x, y * 3, 0);
                var originalGround = ground.GetTile(physical);
                for (int dx = -1; dx <= 1; dx++)
                    Assert.That(host.World.Grid.GetBoundary(new BoundaryCoord(x + dx, y, floor.Axis)).Kind, Is.EqualTo(BoundaryKind.Open));
                Assert.That(host.World.Grid.GetBoundary(doorEdge).Kind, Is.EqualTo(BoundaryKind.Open));
                Assert.That(WallpaperCoverage(home, ReadWallpaperSections(home, hall), x, y, 1), Is.Empty);
                var before = CaptureExpeditionFrame("home-before-floor", null, sampleHome: true);
                for (int dx = -1; dx <= 1; dx++) SetEdge(new BoundaryCoord(x + dx, y, floor.Axis), BoundaryKind.Floor);
                SetEdge(doorEdge, BoundaryKind.ClosedDoor);
                yield return null;
                var paintedFloor = WallpaperCoverage(home, ReadWallpaperSections(home, hall), x, y, 1);
                Assert.That(paintedFloor, Is.Not.Empty);
                Assert.That(paintedFloor.All(section => section.sprite.texture == hallAsset.sprite.texture), Is.True);
                Assert.That(ground.GetTile(physical), Is.EqualTo(floorAsset));
                var door = DoorAt(home, doorEdge);
                Assert.That(door.sprite, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(door.sprite), Is.EqualTo("Assets/Images/Pixel2DCastle1.1/env_objects.png"));
                Assert.That(Quaternion.Angle(door.matrix.rotation, Quaternion.identity), Is.LessThan(.1f));
                var built = CaptureExpeditionFrame("home-built-floor-door", null, sampleHome: true);
                Assert.That(host.GetComponentsInChildren<MeshFilter>(true)
                    .Any(f => f.sharedMesh && f.sharedMesh.name.StartsWith("World Grid Boundaries")), Is.False,
                    "Editing a closed map overlay must not build its meshes.");
                CheckMapOverlay();
                SetEdge(doorEdge, BoundaryKind.OpenDoor);
                yield return null;
                door = DoorAt(home, doorEdge);
                Assert.That(door.sprite, Is.Not.Null);
                Assert.That(Quaternion.Angle(door.matrix.rotation, Quaternion.identity), Is.EqualTo(70f).Within(.1f));
                var opened = CaptureExpeditionFrame("home-open-door", null, sampleHome: true);
                Assert.That(built.Where((pixel, i) => Mathf.Abs(pixel.grayscale - opened[i].grayscale) > .025f).Any(), Is.True,
                    "Opening the door must change the gameplay camera pixels.");
                SetEdge(doorEdge, BoundaryKind.Open);
                for (int dx = -1; dx <= 1; dx++) SetEdge(new BoundaryCoord(x + dx, y, floor.Axis), BoundaryKind.Open);
                yield return null;
                Assert.That(DoorAt(home, doorEdge).sprite, Is.Null);
                Assert.That(WallpaperCoverage(home, ReadWallpaperSections(home, hall), x, y, 1), Is.Empty);
                Assert.That(ground.GetTile(physical), Is.EqualTo(originalGround));
                var cleared = CaptureExpeditionFrame("home-removed-floor-door", null, sampleHome: true);
                CheckMapOverlay();
                int restoredPixels = 0;
                for (int i = 0; i < before.Length; i++)
                    if (Mathf.Abs(before[i].grayscale - built[i].grayscale) > .05f &&
                        Mathf.Abs(before[i].grayscale - cleared[i].grayscale) < .02f) restoredPixels++;
                Assert.That(restoredPixels, Is.GreaterThan(15),
                    "The home camera must draw the new floor and recover its original pixels after removal.");
            }

            void CheckMapOverlay()
            {
                SelectTool("map-tools-toggle", false);
                var boundaryIndices = host.GetComponentsInChildren<MeshFilter>()
                    .Where(f => f.sharedMesh && f.sharedMesh.name.StartsWith("World Grid Boundaries"))
                    .Sum(f => (long)f.sharedMesh.GetIndexCount(0));
                Assert.That(boundaryIndices, Is.EqualTo(6L * host.World.Grid.SolidBoundaries().Count()));
                SelectTool("map-tools-toggle", false);
            }

            IEnumerable VerifyWallpaper()
            {
                var grid = HomeTiles();
                var hall = grid.GetComponentsInChildren<Tilemap>().Single(map => map.name == "Hallway");
                int firstX = (host.World.Grid.Width - 9) / 2, baseY = 1;
                int[] heights = { 2, 3, 5 };
                var edges = new List<BoundaryEdit>();
                for (int i = 0; i < 9; i++)
                {
                    edges.Add(new BoundaryEdit(new BoundaryCoord(firstX + i, baseY, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    edges.Add(new BoundaryEdit(new BoundaryCoord(firstX + i, baseY + heights[i / 3], BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                var original = edges.Select(e => new BoundaryEdit(e.Edge, host.World.Grid.GetBoundary(e.Edge))).ToArray();
                Assert.That(host.World.TryChangeBoundaries(edges, out _, out var failure), Is.True, failure.ToString());
                yield return null;
                for (int i = 0; i < 9; i++)
                    CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, firstX + i, baseY, heights[i / 3]);
                CaptureWallpaper(grid, firstX, baseY);

                int changedX = firstX + 1;
                var merged = WallpaperCoverage(grid, ReadWallpaperSections(grid, hall), changedX, baseY, 2)
                    .FirstOrDefault(section => section.sprite.rect.width > 16 && section.frame.xMin >= firstX * grid.cellSize.x - .001f &&
                        section.frame.xMax <= (firstX + 3) * grid.cellSize.x + .001f);
                Assert.That(merged.sprite, Is.Not.Null, "A contiguous equal-height run must merge across adjacent atlas columns.");
                var mergedRect = merged.sprite.rect;
                var oldRoof = new BoundaryCoord(changedX, baseY + 2, BoundaryAxis.Horizontal);
                var raisedRoof = new BoundaryCoord(changedX, baseY + 5, BoundaryAxis.Horizontal);
                var priorRaised = host.World.Grid.GetBoundary(raisedRoof);
                SetEdge(oldRoof, BoundaryKind.Open);
                SetEdge(raisedRoof, BoundaryKind.Roof);
                yield return null;
                CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, changedX, baseY, 5);
                CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, changedX - 1, baseY, 2);
                CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, changedX + 1, baseY, 2);
                Assert.That(WallpaperCoverage(grid, ReadWallpaperSections(grid, hall), changedX, baseY, 2)
                    .Any(section => section.frame.xMin <= merged.frame.xMin + .001f && section.frame.xMax >= merged.frame.xMax - .001f),
                    Is.False, "A roof change in the middle must split the previous merged run.");
                SetEdge(raisedRoof, priorRaised.Kind);
                SetEdge(oldRoof, BoundaryKind.Roof);
                yield return null;
                CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, changedX, baseY, 2);
                var recoveredSections = ReadWallpaperSections(grid, hall);
                Assert.That(WallpaperCoverage(grid, recoveredSections, changedX, baseY + 2, 3), Is.Empty,
                    "Removed wallpaper must leave no stale body or cornice coverage.");
                Assert.That(recoveredSections.Any(section => section.sprite.rect == mergedRect &&
                    Mathf.Abs(section.frame.xMin - merged.frame.xMin) < .001f &&
                    Mathf.Abs(section.frame.yMin - merged.frame.yMin) < .001f &&
                    Mathf.Abs(section.frame.width - merged.frame.width) < .001f), Is.True,
                    "Restoring the roof must recover the merged run and its atlas rectangle.");
                CheckWallpaperColumn(grid, hall, hallAsset.sprite.texture, changedX - 1, baseY, 2);
                var mapping = host.Coordinates;
                var world = host.World;
                var basis = mapping.CellToWorld * Matrix4x4.Scale(new Vector3(1 / mapping.CellWidth, 1 / mapping.CellHeight, 1));
                host.ReplaceWorld(world, new GridCoordinates(mapping.CellWidth, mapping.CellWidth * 4, basis));
                yield return null;
                var tallGrid = HomeTiles();
                var tallHall = tallGrid.GetComponentsInChildren<Tilemap>().Single(map => map.name == "Hallway");
                for (int i = 0; i < 9; i++)
                    CheckWallpaperColumn(tallGrid, tallHall, hallAsset.sprite.texture, firstX + i, baseY, heights[i / 3]);
                Assert.That(world.TryChangeBoundaries(original, out _, out failure), Is.True, failure.ToString());
                host.ReplaceWorld(world, mapping);
                yield return null;
            }

            void CaptureWallpaper(TileGrid grid, int firstX, int baseY)
            {
                var previous = RenderTexture.active;
                var position = camera.transform.position;
                var size = camera.orthographicSize;
                var rect = camera.rect;
                var raw = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    var center = grid.transform.TransformPoint(new Vector3((firstX + 4.5f) * grid.cellSize.x,
                        (baseY + 2.5f) * 3 * grid.cellSize.y, 0));
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.orthographicSize = 3.15f * host.Coordinates.CellHeight;
                    camera.transform.position = center - camera.transform.forward * Vector3.Dot(center - position, camera.transform.forward);
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderTexture.active = uiTarget;
                    raw.ReadPixels(new Rect(0, 0, raw.width, raw.height), 0, 0);
                    File.WriteAllBytes(EvidencePath(Path.Combine(ExpeditionFrames, "home-wallpaper-detail.png")), raw.EncodeToPNG());
                    Assert.That(source.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath, "Images/Using/Hallway.png"))), Is.True);

                    for (int i = 0; i < 3; i++)
                    {
                        int left = firstX + 3 + i, right = firstX + 3 + (i + 1) % 3;
                        int tested = 0, matched = 0;
                        for (int row = 6; row < 42; row++)
                        for (int col = 0; col < 16; col++)
                        {
                            float expected = source.GetPixel((left % 3) * 16 + col, row).grayscale -
                                source.GetPixel((right % 3) * 16 + col, row).grayscale;
                            if (Mathf.Abs(expected) < .04f) continue;
                            tested++;
                            float contrast = Sample(left, row, col) - Sample(right, row, col);
                            if (contrast * Mathf.Sign(expected) > .012f) matched++;
                        }
                        Assert.That(tested, Is.GreaterThan(0));
                        Assert.That(matched, Is.GreaterThanOrEqualTo(Mathf.CeilToInt(tested * .75f)),
                            $"The camera must show the source wallpaper details in columns {left} and {right}.");
                    }
                    float Sample(int x, int row, int col)
                    {
                        var local = new Vector3((x + (col + .5f) / 16) * grid.cellSize.x,
                            (baseY + (row + .5f) / 16) * grid.cellSize.y * 3, 0);
                        var screen = camera.WorldToScreenPoint(grid.transform.TransformPoint(local));
                        Assert.That(camera.pixelRect.Contains(screen), Is.True);
                        return raw.GetPixel((int)screen.x, (int)screen.y).grayscale;
                    }
                }
                finally
                {
                    camera.rect = rect; camera.orthographicSize = size; camera.transform.position = position;
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(raw); Object.DestroyImmediate(source);
                }
            }

            IEnumerable VerifyHomeStairs()
            {
                var world = host.World;
                var mapping = host.Coordinates;
                var basis = mapping.CellToWorld * Matrix4x4.Scale(new Vector3(1 / mapping.CellWidth, 1 / mapping.CellHeight, 1));
                var transformed = Matrix4x4.TRS(new Vector3(.5f, .25f, 0), Quaternion.Euler(0, 0, 8), Vector3.one) * basis;
                host.ReplaceWorld(world, new GridCoordinates(mapping.CellWidth, mapping.CellHeight, transformed));
                int x = world.Grid.Width / 2;
                var from = new CellCoord(x, 0);
                var to = new CellCoord(x, 3);
                var landing = Enumerable.Range(x - 1, 3).Select(column => new BoundaryCoord(column, to.Y, BoundaryAxis.Horizontal)).ToArray();
                var prior = landing.Select(edge => world.Grid.GetBoundary(edge).Kind).ToArray();
                for (int i = 0; i < landing.Length; i++)
                    if (prior[i] != BoundaryKind.Floor) SetEdge(landing[i], BoundaryKind.Floor);
                var link = new TraversalLink("home-stair-capture", from, to, TraversalKind.Stairs, 100);
                Assert.That(world.TryAddTraversalLink(link, out var failure), Is.True, failure.ToString());
                yield return null;
                var home = HomeTiles();
                var stairs = home.GetComponentsInChildren<Tilemap>().Single(map => map.name == "BuildingBack");
                CheckStairFrame(home, stairs, from, false);
                CheckStairFrame(home, stairs, to, true);
                CaptureExpeditionFrame("home-stair-landings", null);
                Assert.That(world.TryRemoveTraversalLink(link.Id, out failure), Is.True, failure.ToString());
                yield return null;
                Assert.That(stairs.HasTile(new Vector3Int(from.X, from.Y * 3, 0)), Is.False);
                Assert.That(stairs.HasTile(new Vector3Int(to.X, to.Y * 3, 0)), Is.False);
                for (int i = 0; i < landing.Length; i++)
                    if (prior[i] != BoundaryKind.Floor) SetEdge(landing[i], prior[i]);
                host.ReplaceWorld(world, mapping);
                yield return null;
            }

            IEnumerable WaitForCampaignHud()
            {
                // The HUD observes live phase changes while simulation speed is zero.
                double refresh = Time.realtimeSinceStartupAsDouble + .20;
                do { yield return null; } while (Time.realtimeSinceStartupAsDouble < refresh);
            }

            void CheckFullScreen(VisualElement surface)
            {
                var bounds = surface.worldBound;
                var documentBounds = root.worldBound;
                Assert.That(Vector2.Distance(bounds.min, documentBounds.min), Is.LessThanOrEqualTo(1f), surface.name);
                Assert.That(Vector2.Distance(bounds.max, documentBounds.max), Is.LessThanOrEqualTo(1f), surface.name);
                Assert.That(sidebar.worldBound.yMin, Is.GreaterThanOrEqualTo(documentBounds.yMin + documentBounds.height * .65f),
                    "Campaign commands must sit along the bottom of the screen.");
            }

            void CheckRegion()
            {
                Assert.That(camera.enabled, Is.False, "The opaque region chart covers the home camera.");
                Assert.That(layer.ClassListContains("is-open"), Is.True, "The geographic map must be open.");
                Assert.That(chart.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(viewport.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(ActiveFortressView(), Is.Null);
                CheckFullScreen(chart);
            }

            TileGrid CheckFortress()
            {
                Assert.That(camera.enabled, Is.True, "Entering the fortress must resume the world camera.");
                Assert.That(layer.ClassListContains("is-open"), Is.True);
                var view = ActiveFortressView();
                Assert.That(view, Is.Not.Null, "The loaded gameplay scene must contain the fortress tile grid.");
                var home = HomeTiles();
                var homeSpacing = home.GetCellCenterWorld(new Vector3Int(1, 3, 0)) - home.GetCellCenterWorld(Vector3Int.zero);
                var fortSpacing = view.GetCellCenterWorld(new Vector3Int(1, 3, 0)) - view.GetCellCenterWorld(Vector3Int.zero);
                var logicalSpacing = host.Coordinates.GetCellCenterWorld(new CellCoord(1, 1)) -
                    host.Coordinates.GetCellCenterWorld(new CellCoord(0, 0));
                Assert.That(Vector3.Distance(homeSpacing, logicalSpacing), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(fortSpacing, logicalSpacing), Is.LessThan(.0001f));
                Assert.That(camera.rect, Is.EqualTo(new Rect(0, 0, 1, 1)), "The siege camera must fill the screen.");
                Assert.That(chart.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(viewport.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                CheckFullScreen(viewport);
                Assert.That(root.panel.Pick(root.worldBound.center), Is.SameAs(viewport),
                    "The center of the screen must accept battlefield input.");
                return view;
            }

            void CheckHome()
            {
                Assert.That(camera.enabled, Is.True, "Closing the region chart must resume the home camera.");
                Assert.That(layer.ClassListContains("is-open"), Is.False);
                Assert.That(ActiveFortressView(), Is.Null, "Closing the campaign must hide the fortress.");
                Assert.That(host.GetComponent<GridView>().isActiveAndEnabled, Is.True);
                Assert.That(camera.transform.position, Is.EqualTo(homePosition));
                Assert.That(Quaternion.Angle(camera.transform.rotation, homeRotation), Is.LessThan(.01f));
                Assert.That(camera.orthographicSize, Is.EqualTo(homeSize).Within(.0001f));
                Assert.That(camera.rect, Is.EqualTo(homeRect));
            }

            TileGrid ActiveFortressView() => host.gameObject.scene.GetRootGameObjects()
                .SelectMany(obj => obj.GetComponentsInChildren<TileGrid>())
                .SingleOrDefault(view => view.name == "Fortress Grid");

            Vector3 CellScreen(TileGrid view, CellCoord cell)
            {
                var floorCenter = new Vector3Int(cell.X, cell.Y * 3 + 1, 0);
                var screen = camera.WorldToScreenPoint(view.GetCellCenterWorld(floorCenter));
                Assert.That(screen.z, Is.GreaterThan(0));
                Assert.That(camera.pixelRect.Contains(screen), Is.True, $"Fortress cell {cell} must be on camera at {screen}.");
                return screen;
            }

            void CheckGameplayArt(TileGrid view)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/DoorSpriteUnlit.mat");
                Assert.That(material, Is.Not.Null);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/CharacterPrefab.prefab");
                var character = prefab.GetComponentInChildren<SpriteRenderer>(true).sprite;
                var planes = GeometryUtility.CalculateFrustumPlanes(camera);
                var maps = view.GetComponentsInChildren<Tilemap>();
                foreach (var (layerName, asset) in new[] {
                    ("Hallway", "Hallway_1"), ("Wall", "sprite3 1_5"), ("Ground", "sprite3 1_7"), ("BuildingBack", "") })
                {
                    var map = maps.Single(m => m.name == layerName);
                    var renderer = map.GetComponent<TilemapRenderer>();
                    Assert.That(InCamera(renderer), Is.True, layerName);
                    Assert.That(renderer.sharedMaterial, Is.EqualTo(material), layerName);
                    var used = new TileBase[map.GetUsedTilesCount()];
                    Assert.That(map.GetUsedTilesNonAlloc(used), Is.GreaterThan(0), layerName);
                    if (layerName == "Hallway")
                    {
                        Assert.That(used.Cast<Tile>().All(tile => tile.sprite && tile.sprite.texture == hallAsset.sprite.texture), Is.True,
                            "Wallpaper slices must use the authored hallway atlas.");
                    }
                    else if (asset.Length > 0)
                    {
                        var source = AssetDatabase.LoadAssetAtPath<TileBase>($"Assets/Images/Using/Palette/{asset}.asset");
                        Assert.That(source, Is.Not.Null, asset);
                        Assert.That(used, Does.Contain(source), layerName);
                    }
                }
                var sprites = view.GetComponentsInChildren<SpriteRenderer>();
                CheckCompany("Garrison");
                if (host.World.Campaign.Members.Any(m => !string.IsNullOrEmpty(m.EntryId))) CheckCompany("Party");

                void CheckCompany(string name)
                {
                    var company = view.GetComponentsInChildren<Transform>().Single(t => t.name == name);
                    Assert.That(sprites.Any(r => r.transform.IsChildOf(company) && InCamera(r) && r.sprite != null &&
                        r.sprite.texture == character.texture && r.sharedMaterial == material), Is.True,
                        $"{name} must put a GameplayScene character sprite in front of the gameplay camera.");
                }
                bool InCamera(Renderer r) => r != null && r.enabled && (camera.cullingMask & (1 << r.gameObject.layer)) != 0 &&
                    GeometryUtility.TestPlanesAABB(planes, r.bounds);
            }

            Color[] CaptureExpeditionFrame(string name, TileGrid view, bool saveCamera = false, bool sampleHome = false)
            {
                var previous = RenderTexture.active;
                var texture = new Texture2D(uiTarget.width, uiTarget.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = uiTarget;
                    GL.Clear(true, true, camera.backgroundColor);
                    if (camera.enabled)
                        RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                    var area = new Rect(0, 0, texture.width, texture.height);
                    Color[] samples = null;
                    if (sampleHome)
                    {
                        RenderTexture.active = uiTarget;
                        texture.ReadPixels(area, 0, 0);
                        var cameraPixels = new List<Color>();
                        for (int y = 6; y < texture.height; y += 12)
                        for (int x = 6; x < texture.width; x += 12) cameraPixels.Add(texture.GetPixel(x, y));
                        samples = cameraPixels.ToArray();
                    }
                    Vector3 pin = default;
                    Color cameraPixel = default;
                    if (view != null)
                    {
                        if (saveCamera) CheckGameplayArt(view);
                        var layout = host.World.Campaign.Forts.Single(f => f.Id == host.World.Campaign.FortId).Layout;
                        pin = CellScreen(view, layout.Lever);
                        var adjacent = CellScreen(view, new CellCoord(layout.Lever.X + 1, layout.Lever.Y));
                        int radius = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(pin, adjacent) * 1.5f));
                        RenderTexture.active = uiTarget;
                        texture.ReadPixels(area, 0, 0);
                        if (name == "fortress-at-lever")
                            CheckExteriorPixels(camera, view, host.World.Campaign.BattlefieldGrid, texture, uiTarget);
                        cameraPixel = texture.GetPixel((int)pin.x, (int)pin.y);
                        var region = texture.GetPixels((int)pin.x - radius, (int)pin.y - radius, radius * 2, radius * 2);
                        Assert.That(region.Max(p => p.grayscale) - region.Min(p => p.grayscale), Is.GreaterThan(.06f),
                            "The gameplay camera must draw light and dark map pixels around the lever before rendering the HUD.");
                        if (saveCamera)
                            File.WriteAllBytes(EvidencePath(Path.Combine(ExpeditionFrames, name + "-camera.png")), texture.EncodeToPNG());
                    }
                    RenderOffscreenPanels();
                    RenderTexture.active = uiTarget;
                    texture.ReadPixels(area, 0, 0);
                    texture.Apply();
                    if (view != null)
                    {
                        var visible = texture.GetPixel((int)pin.x, (int)pin.y);
                        Assert.That(Mathf.Max(Mathf.Abs(visible.r - cameraPixel.r), Mathf.Abs(visible.g - cameraPixel.g),
                            Mathf.Abs(visible.b - cameraPixel.b)), Is.LessThan(.025f), "The command HUD must leave the lever visible.");
                    }
                    File.WriteAllBytes(EvidencePath(Path.Combine(ExpeditionFrames, name + ".png")), texture.EncodeToPNG());
                    return samples;
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
            }

            void Click(string name)
            {
                var button = root.Q<Button>(name);
                Assert.That(button, Is.Not.Null, name);
                Assert.That(button.enabledInHierarchy, Is.True, name);
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = button;
                button.SendEvent(submit);
            }
            void Depart(ExpeditionMode mode, string[] ids)
            {
                Assert.That(layer.Q<Button>(mode == ExpeditionMode.Direct ? "campaign-mode-direct" :
                    "campaign-mode-auto").ClassListContains("selected"), Is.True);
                foreach (var id in ids)
                    Assert.That(layer.Q<Button>("campaign-resident-" + id).ClassListContains("selected"), Is.True, id);
                Click("campaign-depart");
            }
            void Deploy(string entry, ExpeditionOrder order, string[] ids)
            {
                Assert.That(layer.Q<Button>(order == ExpeditionOrder.OpenGateQuietly ? "campaign-order-quiet" :
                    "campaign-order-assault").ClassListContains("selected"), Is.True);
                Assert.That(layer.Q<Button>("campaign-entry-" + entry).ClassListContains("selected"), Is.True);
                foreach (string id in ids)
                    Assert.That(layer.Q<Button>("campaign-resident-" + id).ClassListContains("selected"), Is.True);
                var campaign = host.World.Campaign;
                var fort = campaign.Forts.Single(f => f.Id == campaign.FortId);
                var goal = order == ExpeditionOrder.OpenGateQuietly ? fort.Layout.Lever : fort.Layout.Objective;
                var screen = CellScreen(CheckFortress(), goal);
                var panel = root.panel.visualTree.worldBound;
                var point = new Vector2(panel.xMin + screen.x / uiTarget.width * panel.width,
                    panel.yMin + (1 - screen.y / uiTarget.height) * panel.height);
                Assert.That(sidebar.worldBound.Contains(point), Is.False, "The command target must be accessible outside the sidebar.");
                var target = root.panel.Pick(point);
                Assert.That(target == viewport || target != null && viewport.Contains(target), Is.True,
                    $"The projected lever must pick the battlefield, got {target?.name} at {point}.");
                using var click = ClickEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
                click.target = target;
                target.SendEvent(click);
            }
            string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static void ProfileFortLayoutCost()
        {
            var authored = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.FortressSiteSO>(
                "Assets/Settings/World/SandboxContent/East watch fortress.asset");
            var samples = new List<FortLayoutCost>();
            foreach (bool large in new[] { false, true })
            {
                var asset = Object.Instantiate(authored);
                var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>(
                    "Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                try
                {
                    if (large)
                    {
                        using var data = new SerializedObject(asset);
                        data.FindProperty("dimensions").vector2IntValue = new Vector2Int(192, 144);
                        data.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using (var content = new SerializedObject(catalog))
                    {
                        var forts = content.FindProperty("expeditionForts");
                        forts.arraySize = 1;
                        forts.GetArrayElementAtIndex(0).objectReferenceValue = asset;
                        content.ApplyModifiedPropertiesWithoutUndo();
                    }
                    for (int i = 0; i < 3; i++) catalog.CreateWorld(4, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                    System.GC.Collect();
                    long retainedBefore = System.GC.GetTotalMemory(true);
                    long allocatedBefore = System.GC.GetAllocatedBytesForCurrentThread();
                    var definitions = new DungeonStory.World.Runtime.GridWorld[8];
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < definitions.Length; i++) definitions[i] = catalog.CreateWorld(4, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                    timer.Stop();
                    long allocated = System.GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                    long retained = System.GC.GetTotalMemory(true) - retainedBefore;
                    var layout = definitions[0].Campaign.Forts[0].Layout;
                    samples.Add(new FortLayoutCost { width = layout.Width, height = layout.Height,
                        worlds = definitions.Length, allocatedBytesPerWorld = allocated / definitions.Length,
                        retainedBytesPerWorld = retained / definitions.Length, millisecondsPerWorld = timer.Elapsed.TotalMilliseconds / definitions.Length });
                    System.GC.KeepAlive(definitions);
                }
                finally { Object.DestroyImmediate(asset); Object.DestroyImmediate(catalog); }
            }
            File.WriteAllText(EvidencePath("fort-layout-cost.json"), JsonUtility.ToJson(new FortLayoutCosts { samples = samples.ToArray() }, true));
        }
        [System.Serializable] private sealed class FortLayoutCosts { public FortLayoutCost[] samples; }
        [System.Serializable] private sealed class FortLayoutCost
        {
            public int width, height, worlds;
            public long allocatedBytesPerWorld, retainedBytesPerWorld;
            public double millisecondsPerWorld;
        }

        private static Rect OpaqueSpriteRect(Sprite sprite)
        {
            // The original InteriorDoor sprite includes transparent padding beneath its sill.
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                var spritePath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, AssetDatabase.GetAssetPath(sprite.texture));
                Assert.That(source.LoadImage(File.ReadAllBytes(spritePath)), Is.True);
                var rect = sprite.rect;
                var pixels = source.GetPixels32();
                int width = Mathf.RoundToInt(rect.width), height = Mathf.RoundToInt(rect.height);
                int minX = width, minY = height, maxX = 0, maxY = 0;
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (pixels[((int)rect.y + y) * source.width + (int)rect.x + x].a == 0) continue;
                    minX = Mathf.Min(x, minX); minY = Mathf.Min(y, minY);
                    maxX = Mathf.Max(x + 1, maxX); maxY = Mathf.Max(y + 1, maxY);
                }
                Assert.That(maxY, Is.GreaterThan(minY), sprite.name);
                var pivot = sprite.pivot;
                var ppu = sprite.pixelsPerUnit;
                return Rect.MinMaxRect((minX - pivot.x) / ppu, (minY - pivot.y) / ppu,
                    (maxX - pivot.x) / ppu, (maxY - pivot.y) / ppu);
            }
            finally { Object.DestroyImmediate(source); }
        }

        private static List<(Vector3Int key, Sprite sprite, Matrix4x4 matrix, Rect frame)> ReadWallpaperSections(TileGrid grid, Tilemap map)
        {
            var sections = new List<(Vector3Int key, Sprite sprite, Matrix4x4 matrix, Rect frame)>();
            foreach (var key in map.cellBounds.allPositionsWithin)
            {
                var sprite = map.GetSprite(key);
                if (!sprite) continue;
                var matrix = TileInGrid(grid, map, key);
                var local = new Rect(-sprite.pivot / sprite.pixelsPerUnit, sprite.rect.size / sprite.pixelsPerUnit);
                sections.Add((key, sprite, matrix, BoundsInGrid(matrix, local)));
            }
            return sections;
        }

        private static List<(Vector3Int key, Sprite sprite, Matrix4x4 matrix, Rect frame)> WallpaperCoverage(TileGrid grid,
            List<(Vector3Int key, Sprite sprite, Matrix4x4 matrix, Rect frame)> sections, int x, int floorY, int height)
        {
            float left = x * grid.cellSize.x, right = left + grid.cellSize.x;
            float bottom = floorY * 3 * grid.cellSize.y, top = bottom + height * 3 * grid.cellSize.y;
            return sections.Where(section => section.frame.xMax > left + .0001f && section.frame.xMin < right - .0001f &&
                section.frame.yMax > bottom + .0001f && section.frame.yMin < top - .0001f)
                .OrderBy(section => section.frame.yMin).ThenBy(section => section.key.z).ToList();
        }

        private static void CheckWallpaperColumn(TileGrid grid, Tilemap map, Texture2D atlas, int x, int floorY, int height) =>
            CheckWallpaperColumn(grid, ReadWallpaperSections(grid, map), atlas, x, floorY, height);

        private static void CheckWallpaperColumn(TileGrid grid,
            List<(Vector3Int key, Sprite sprite, Matrix4x4 matrix, Rect frame)> sections, Texture2D atlas, int x, int floorY, int height)
        {
            float pixel = grid.cellSize.x / 16;
            float left = x * grid.cellSize.x;
            float baseLine = grid.CellToLocal(new Vector3Int(x, floorY * 3, 0)).y;
            int rows = Mathf.RoundToInt(height * grid.cellSize.y * 3 / pixel), painted = 0;
            foreach (var section in WallpaperCoverage(grid, sections, x, floorY, height))
            {
                var sprite = section.sprite;
                Assert.That(sprite.texture, Is.EqualTo(atlas));
                int span = Mathf.RoundToInt(sprite.rect.width / 16);
                Assert.That(span, Is.GreaterThanOrEqualTo(1));
                Assert.That(sprite.rect.width, Is.EqualTo(span * 16));
                Assert.That(section.frame.xMin, Is.EqualTo(section.key.x * grid.cellSize.x).Within(.001f));
                Assert.That(section.frame.width, Is.EqualTo(span * grid.cellSize.x).Within(.001f));
                Assert.That(section.frame.xMin, Is.LessThanOrEqualTo(left + .001f));
                Assert.That(section.frame.xMax, Is.GreaterThanOrEqualTo(left + grid.cellSize.x - .001f));
                Assert.That(section.matrix.MultiplyVector(Vector3.right).x, Is.GreaterThan(0), "Wallpaper UVs must run left to right.");
                var localLeft = section.matrix.inverse.MultiplyPoint3x4(new Vector3(left, section.frame.yMin, 0));
                float sourceX = sprite.rect.x + localLeft.x * sprite.pixelsPerUnit + sprite.pivot.x;
                Assert.That(sourceX, Is.EqualTo((x % 3) * 16).Within(.001f), $"Atlas column at interior x={x}.");
                Assert.That(sourceX + 16, Is.LessThanOrEqualTo(sprite.rect.xMax + .001f), "A merged slice must not wrap across the atlas edge.");
                Assert.That(section.frame.yMin, Is.EqualTo(baseLine + painted * pixel).Within(.001f), "Gap or overlap between wallpaper sections.");
                Assert.That(section.frame.height, Is.EqualTo(sprite.rect.height * pixel).Within(.001f));
                Assert.That(section.frame.width / section.frame.height,
                    Is.EqualTo(sprite.rect.width / sprite.rect.height).Within(.015f), "Wallpaper must retain source pixel proportions.");
                for (int row = 0; row < sprite.rect.height; row++, painted++)
                {
                    int expectedRow = painted < 16 ? painted :
                        painted >= rows - 16 ? 32 + painted - (rows - 16) : 16 + (painted - 16) % 16;
                    Assert.That(sprite.rect.y + row, Is.EqualTo(expectedRow), $"Source row at wallpaper column {x}, height {painted}.");
                }
            }
            Assert.That(painted, Is.EqualTo(rows), $"Wallpaper must cover all {height} cells without repeating the border.");
        }

        private static void CheckExteriorPixels(Camera camera, TileGrid view, DungeonStory.World.Spatial.Grid grid, Texture2D image, RenderTexture target)
        {
            Assert.That(new Vector2Int(image.width, image.height), Is.EqualTo(new Vector2Int(2560, 1440)));
            var shell = new List<CellCoord>();
            for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var cell = new CellCoord(x, y);
                if (grid.TryGetCell(cell, out var data) && data.Area == CellArea.Blocked && data.Terrain == TerrainKind.Ground) shell.Add(cell);
            }
            Assert.That(shell, Is.Not.Empty);
            int left = shell.Min(c => c.X), right = shell.Max(c => c.X);
            int low = shell.Min(c => c.Y), high = shell.Max(c => c.Y);
            var checks = new[] {
                shell.Where(c => c.Y == low).OrderBy(c => c.X).First(),
                shell.Where(c => c.X == left && c.Y < high).OrderByDescending(c => c.Y).First(),
                shell.Where(c => c.X == right && c.Y < high).OrderBy(c => Mathf.Abs(c.Y - (low + high) * .5f)).First(),
                shell.Where(c => c.Y == high).OrderBy(c => Mathf.Abs(c.X - (left + right) * .5f)).First()
            };
            Assert.That(checks.Distinct().Count(), Is.EqualTo(4), "Lower wall, upper left, right wall, and roof must be visible.");
            var background = view.transform.Find("Dungeon Terrain/Background");
            Assert.That(background, Is.Not.Null);
            Assert.That(background.GetComponentsInChildren<SpriteRenderer>().Any(r => r.enabled && !r.forceRenderingOff && r.sprite != null), Is.True);
            var foreground = view.GetComponentsInChildren<Renderer>().Where(r => !r.forceRenderingOff && !r.transform.IsChildOf(background)).ToArray();
            var previous = RenderTexture.active;
            var referenceTarget = RenderTexture.GetTemporary(target.descriptor);
            var referenceImage = new Texture2D(image.width, image.height, TextureFormat.RGB24, false);
            Color32[] reference;
            try
            {
                foreach (var renderer in foreground) renderer.forceRenderingOff = true;
                RenderTexture.active = referenceTarget;
                GL.Clear(true, true, camera.backgroundColor);
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = referenceTarget });
                RenderTexture.active = referenceTarget;
                referenceImage.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0, false);
                reference = referenceImage.GetPixels32();
            }
            finally
            {
                foreach (var renderer in foreground) renderer.forceRenderingOff = false;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(referenceTarget);
                Object.DestroyImmediate(referenceImage);
            }
            foreach (var cell in checks)
            {
                var min = view.CellToWorld(new Vector3Int(cell.X, cell.Y * 3, 0));
                var horizontal = view.CellToWorld(new Vector3Int(cell.X + 1, cell.Y * 3, 0)) - min;
                var vertical = view.CellToWorld(new Vector3Int(cell.X, (cell.Y + 1) * 3, 0)) - min;
                // Include multiple source texels in both axes, away from legitimate trim on the room boundary.
                for (int y = 3; y <= 13; y++)
                for (int x = 3; x <= 13; x++)
                {
                    var pixel = camera.WorldToScreenPoint(min + horizontal * (x / 16f) + vertical * (y / 16f));
                    Assert.That(camera.pixelRect.Contains(pixel), Is.True, cell.ToString());
                    Color32 actual = image.GetPixel((int)pixel.x, (int)pixel.y);
                    var expected = reference[(int)pixel.y * image.width + (int)pixel.x];
                    int difference = Mathf.Max(Mathf.Abs(actual.r - expected.r), Mathf.Abs(actual.g - expected.g), Mathf.Abs(actual.b - expected.b));
                    Assert.That(difference, Is.Zero, $"Exterior at {cell} obscures the backdrop near {pixel}.");
                }
            }
        }

        private static void CheckFortressStructure(TileGrid view, FortLayout layout, DungeonStory.World.Spatial.Grid grid)
        {
            var maps = view.GetComponentsInChildren<Tilemap>();
            var halls = maps.Single(map => map.name == "Hallway");
            var hallSections = ReadWallpaperSections(view, halls);
            var hallAtlas = AssetDatabase.LoadAssetAtPath<Tile>("Assets/Images/Using/Palette/Hallway_1.asset").sprite.texture;
            Assert.That(view.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Cutaway" || t.name == "Masonry"), Is.False);
            var ground = maps.Single(map => map.name == "Ground");
            var stairs = maps.Single(map => map.name == "BuildingBack");
            var stackedRooms = false;
            var tallInterior = false;
            for (int x = 0; x < grid.Width; x++)
            {
                int previousRoom = -1;
                for (int y = 0; y < grid.Height; y++)
                {
                    if (!layout.IsFloor(new CellCoord(x, y))) continue;
                    int height = 0;
                    while (grid.TryGetCell(new CellCoord(x, y + height), out var air) &&
                        air.Area == CellArea.Interior && (height == 0 || !layout.IsFloor(new CellCoord(x, y + height))))
                        height++;
                    var ceiling = grid.GetBoundary(new BoundaryCoord(x, y + height, BoundaryAxis.Horizontal));
                    Assert.That(ceiling.Kind == BoundaryKind.Floor || ceiling.Kind == BoundaryKind.Roof, Is.True,
                        $"Uncovered room above ({x},{y}).");
                    Assert.That(ground.HasTile(new Vector3Int(x, 3 * (y + height), 0)), Is.True,
                        $"The ceiling above ({x},{y}) must render on its boundary.");
                    if (height >= 2)
                    {
                        CheckWallpaperColumn(view, hallSections, hallAtlas, x, y, height);
                        if (height == 3) tallInterior = true;
                        stackedRooms |= previousRoom >= 0;
                        previousRoom = y;
                    }
                }
            }
            var walls = maps.Single(map => map.name == "Wall");
            for (int y = 0; y < grid.Height; y++)
            for (int x = 1; x < grid.Width; x++)
            {
                grid.TryGetCell(new CellCoord(x - 1, y), out var left);
                grid.TryGetCell(new CellCoord(x, y), out var right);
                bool seam = left.Area == CellArea.Interior && right.Area == CellArea.Blocked ||
                    left.Area == CellArea.Blocked && right.Area == CellArea.Interior;
                if (!seam) continue;
                Assert.That(grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).Kind,
                    Is.EqualTo(BoundaryKind.Wall), $"The solid shell must close the wallpaper edge at ({x},{y}).");
                for (int row = 0; row < 3; row++)
                    Assert.That(walls.HasTile(new Vector3Int(x, y * 3 + row, 0)), Is.True,
                        $"Missing continuous wall trim at ({x},{y}) subtile {row}.");
            }
            Assert.That(stackedRooms, Is.True, "An upper and a lower walkable room must overlap in the same column.");
            for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.Area == CellArea.Blocked)
                {
                    Assert.That(WallpaperCoverage(view, hallSections, x, y, 1), Is.Empty,
                        $"Wallpaper coverage in exterior cell ({x},{y}).");
                    for (int row = 0; row < 3; row++)
                    {
                        var key = new Vector3Int(x, y * 3 + row, 0);
                        Assert.That(stairs.HasTile(key), Is.False, $"Stair art in exterior cell {key}.");
                    }
                }
            Assert.That(tallInterior, Is.True, "The fortress needs rooms with three cells of clearance.");
            Assert.That(layout.Stairs, Is.Not.Empty);
            var props = view.GetComponentsInChildren<SpriteRenderer>().Where(r =>
                r.enabled && (r.transform.parent == view.transform || r.name == "Door")).ToArray();
            var doorMap = view.GetComponentsInChildren<Tilemap>().Single(m => m.name == "Doors");
            var batchedDoors = new List<(Sprite sprite, Matrix4x4 matrix)>();
            foreach (var key in doorMap.cellBounds.allPositionsWithin)
                if (doorMap.GetSprite(key) is Sprite sprite) batchedDoors.Add((sprite, TileInGrid(view, doorMap, key)));
            foreach (var prop in props.Where(r => r.transform.parent == view.transform))
            {
                var center = prop.transform.TransformPoint(OpaqueSpriteRect(prop.sprite).center);
                var key = view.WorldToCell(center);
                var cell = new CellCoord(key.x, Mathf.FloorToInt(key.y / 3f));
                Assert.That(grid.TryGetCell(cell, out var data) && data.Area != CellArea.Blocked, Is.True,
                    $"Interior ornament {prop.name} occupies exterior cell {cell}.");
            }
            foreach (var link in layout.Stairs)
            {
                CheckBay(link.From, link.From.Y > link.To.Y);
                CheckBay(link.To, link.To.Y > link.From.Y);
            }

            void CheckBay(CellCoord end, bool upper)
            {
                var ink = CheckStairFrame(view, stairs, end, upper);
                for (int dy = 0; dy < 3; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var cell = new CellCoord(end.X + dx, end.Y + dy);
                    Assert.That(grid.TryGetCell(cell, out var contents) && contents.Area == CellArea.Interior, Is.True,
                        $"Stair landing {end} requires clear room at {cell}.");
                    if (dy > 0) Assert.That(grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal)).Kind, Is.EqualTo(BoundaryKind.Open));
                    if (dx > -1) Assert.That(grid.GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.Open));
                }
                for (int dx = -1; dx <= 1; dx++)
                {
                    var ceilingKey = new Vector3Int(end.X + dx, 3 * (end.Y + 3), 0);
                    var beam = ground.GetSprite(ceilingKey);
                    Assert.That(beam, Is.Not.Null, $"Missing ceiling beam over stair {end}.");
                    var underside = BoundsInGrid(TileInGrid(view, ground, ceilingKey), OpaqueSpriteRect(beam)).yMin;
                    Assert.That(ink.yMax, Is.LessThanOrEqualTo(underside + .001f), $"Ceiling clips stair at {end}.");
                }
                foreach (var prop in props)
                {
                    var matrix = view.transform.worldToLocalMatrix * prop.transform.localToWorldMatrix;
                    var bounds = prop.sprite.bounds;
                    if (!ink.Overlaps(BoundsInGrid(matrix, Rect.MinMaxRect(bounds.min.x, bounds.min.y, bounds.max.x, bounds.max.y)))) continue;
                    Assert.That(ink.Overlaps(BoundsInGrid(matrix, OpaqueSpriteRect(prop.sprite))), Is.False,
                        $"{prop.name} overlaps the stair opening at {end}.");
                }
                foreach (var door in batchedDoors)
                    Assert.That(ink.Overlaps(BoundsInGrid(door.matrix, OpaqueSpriteRect(door.sprite))), Is.False,
                        $"A batched door overlaps the stair opening at {end}.");
            }
        }

        private static Rect CheckStairFrame(TileGrid grid, Tilemap stairs, CellCoord end, bool upper)
        {
            var key = new Vector3Int(end.X, end.Y * 3, 0);
            var sprite = stairs.GetSprite(key);
            Assert.That(sprite, Is.Not.Null, $"Missing stair opening at {end}.");
            Assert.That(AssetDatabase.GetAssetPath(sprite.texture), Is.EqualTo("Assets/Images/Stair.png"));
            Assert.That(sprite.rect, Is.EqualTo(new Rect(0, upper ? 48 : 0, 48, 48)));
            Assert.That(sprite.pixelsPerUnit, Is.EqualTo(16));
            var matrix = TileInGrid(grid, stairs, key);
            var pivot = sprite.pivot;
            var frame = BoundsInGrid(matrix, new Rect(-pivot.x / 16, -pivot.y / 16, 3, 3));
            var origin = grid.CellToLocal(key);
            float width = grid.cellSize.x, height = grid.cellSize.y * 3;
            Assert.That(frame.center.x, Is.EqualTo(origin.x + width * .5f).Within(.01f), end.ToString());
            Assert.That(frame.yMin, Is.EqualTo(origin.y).Within(.01f), end.ToString());
            Assert.That(frame.width, Is.EqualTo(3 * width).Within(.01f));
            Assert.That(frame.height, Is.EqualTo(3 * height).Within(.01f));
            var ink = BoundsInGrid(matrix, OpaqueSpriteRect(sprite));
            Assert.That(ink.yMin, Is.EqualTo(origin.y).Within(.01f), "Visible stair pixels must meet their own landing.");
            Assert.That(ink.yMax, Is.LessThan(origin.y + 3 * height), "The visible stair opening must fit below the ceiling.");
            return ink;
        }

        private static Matrix4x4 TileInGrid(TileGrid grid, Tilemap map, Vector3Int key) =>
            grid.transform.worldToLocalMatrix * map.transform.localToWorldMatrix *
            Matrix4x4.Translate(map.CellToLocal(key)) * map.GetTransformMatrix(key);

        private static Rect BoundsInGrid(Matrix4x4 matrix, Rect source)
        {
            var a = matrix.MultiplyPoint3x4(source.min);
            var b = matrix.MultiplyPoint3x4(source.max);
            var c = matrix.MultiplyPoint3x4(new Vector3(source.xMin, source.yMax));
            var d = matrix.MultiplyPoint3x4(new Vector3(source.xMax, source.yMin));
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x, c.x, d.x), Mathf.Min(a.y, b.y, c.y, d.y),
                Mathf.Max(a.x, b.x, c.x, d.x), Mathf.Max(a.y, b.y, c.y, d.y));
        }
    }
}
