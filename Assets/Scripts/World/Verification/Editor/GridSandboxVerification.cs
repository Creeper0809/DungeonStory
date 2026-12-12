using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Navigation;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace DungeonStory.World.Editor
{
    [InitializeOnLoad]
    public static partial class GridSandboxVerification
    {
        public const string ScenePath = "Assets/Scenes/GridSandbox.unity";
        private const string ActiveKey = "DungeonStory.NewGrid.PlayVerification";
        private static int phase, nextFrame;
        private static string admissionsActor;
        private static CellCoord escortStart, escortGoal, guardStart;
        private static string escortResident;
        private static int escortFrame;
        private static string escortFramePrefix;
        private static string[] capturedEquipment;
        private static GridWorldBehaviour host;
        private static RenderTexture renderTarget;
        private static RenderTexture uiTarget, previousUiTarget;
        private static PanelSettings capturedPanel;
        private static long environmentBefore;
        private static float temperatureBefore, expectedDebugApplied;
        private static int debugClickIndex, overlayRefreshBefore;
        private static long compoundGridRevision, compoundRoomRevision;
        private static float compoundStarted;
        private static double walkStarted, cleanWalkSeconds;
        private static CellCoord debugClickCell;
        public static void VerifyPersistence()
        {
            RequireBatch();
            GridPersistenceTests.RoundTripPreservesGameplayAndRebuildsDerivedState();
            GridPersistenceTests.MalformedCandidatesAreRejectedWithoutChangingLiveWorld();
            GridPersistenceTests.CustomModulesRequireAnExplicitSaveContractAndRegistration();
            GridPersistenceTests.FilesRoundTripReplaceAndRejectDamage();
            File.WriteAllText(EvidencePath("grid-persistence-core.txt"), "PASS: spatial/support/link and environment round trip; natural continuation; invalid candidate rejection; module contract; file replacement and failure preservation.\n");
        }
        public static void ConfigureEnvironmentModulesAndVerify()
        {
            RequireBatch();
            GridCoreTests.BoundsRejectNegativeAndUpperEdges(); GridCoreTests.InvalidDefinitionsFailWithoutClamping();
            GridCoreTests.FloorPitchAndNegativeCoordinatesAreNotRoundedOrClamped(); GridCoreTests.TranslatedRotatedScaledCentersRoundTrip();
            GridCoreTests.InvalidMappingAndWorldPointFailExplicitly(); GridCoreTests.WorldsOwnIndependentStateAndCoordinateIdentity();
            GridPlacementTests.MultiCellFailureLeavesNoPartialState(); GridPlacementTests.FootprintOwnershipAndLayers();
            GridPlacementTests.SupportAndRemovalProtectRemainingPlacements(); GridPlacementTests.AttachmentsAndBoundaryOrientation();
            GridNavigationTests.HorizontalDoorsAndBlockedCells(); GridNavigationTests.WeightedLinksReachabilityAndPermissions(); GridNavigationTests.EnvironmentCostsAndNoThermalPortals();
            VerifyEnvironment();
            var definition = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            var data = new SerializedObject(definition);
            data.FindProperty("floorCount").intValue = 3; data.FindProperty("cellsPerFloor").intValue = 3;
            data.FindProperty("cellHeight").floatValue = 1; data.FindProperty("cellWidth").floatValue = 1;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(definition); AssetDatabase.SaveAssets();
            Assert.That(definition.Height, Is.EqualTo(9));
            var coordinates = new GridCoordinates(definition.CellWidth, definition.CellHeight, Matrix4x4.identity);
            Assert.That(coordinates.WorldToCell(new Vector3(2.2f, 2.9f)).Y, Is.EqualTo(2));
            Assert.That(coordinates.WorldToCell(new Vector3(2.2f, 3.1f)).Y, Is.EqualTo(3));
            EditorSceneManager.OpenScene(ScenePath);
            var target = SceneManager.GetActiveScene().GetRootGameObjects().Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
            var overlay = target.GetComponent<GridGasOverlay>(); if (overlay == null) overlay = target.gameObject.AddComponent<GridGasOverlay>();
            const string materialPath = "Assets/Settings/World/GridGas.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                var shader = Shader.Find("DungeonStory/World/GasOverlay"); Assert.That(shader, Is.Not.Null);
                material = new Material(shader); AssetDatabase.CreateAsset(material, materialPath);
            }
            SetReference(overlay, "host", target); SetReference(overlay, "material", material);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene); Assert.That(EditorSceneManager.SaveScene(target.gameObject.scene), Is.True); AssetDatabase.SaveAssets();
            File.WriteAllText(EvidencePath("environment-modules-core.txt"), "PASS: 18 behavior scenarios; unit cells / 3 rows per floor; room temperature and volume/merge/split; local gas/doors/ventilation; independent light; module and gas-data extension; scene overlay authored.\n");
        }
        public static void ConfigureNavigationAndVerify()
        {
            RequireBatch();
            GridNavigationTests.HorizontalDoorsAndBlockedCells();
            GridNavigationTests.WeightedLinksReachabilityAndPermissions();
            GridNavigationTests.EnvironmentCostsAndNoThermalPortals();
            EditorSceneManager.OpenScene(ScenePath);
            var target = SceneManager.GetActiveScene().GetRootGameObjects()
                .Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
            var view = target.GetComponent<GridNavigationView>();
            if (view == null) view = target.gameObject.AddComponent<GridNavigationView>();
            const string markerPath = "Assets/Settings/World/GridMover.mat";
            var marker = AssetDatabase.LoadAssetAtPath<Material>(markerPath);
            if (marker == null)
            {
                marker = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                marker.SetColor("_BaseColor", new Color(1, .2f, .65f)); marker.SetFloat("_Cull", 0);
                AssetDatabase.CreateAsset(marker, markerPath);
            }
            SetReference(view, "host", target);
            SetReference(view, "routeMaterial", AssetDatabase.LoadAssetAtPath<Material>("Assets/Settings/World/GridLines.mat"));
            SetReference(view, "pointMaterial", marker);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            Assert.That(EditorSceneManager.SaveScene(target.gameObject.scene), Is.True); AssetDatabase.SaveAssets();
            File.WriteAllText(EvidencePath("grid-navigation-core.txt"), "PASS: horizontal/support/door/water rules, weighted links/permissions/direction, reachable costs, live invalidation and independent thermal topology; mover authored.\n");
            Debug.Log("GRID_NAVIGATION_CORE=PASS; scenarios=3");
        }
        private static Mouse simulatedMouse;
        private static InputSettings previousInputSettings, verificationInputSettings;
        private static string error;
        public static void VerifyEnvironment()
        {
            RequireBatch();
            GridEnvironmentTests.EnclosureAndDoorQueriesAreCurrent();
            GridEnvironmentTests.RoomHeatVolumeMergeSplitAndPendingEnergy();
            GridEnvironmentTests.GasSpreadsLocallyAndObeysDoorsAndVentilation();
            GridEnvironmentTests.TimePartitionLightAndInvalidInputs();
            GridEnvironmentTests.NewModuleAndGasDefinitionUseExistingRoutes();
            File.WriteAllText(EvidencePath("grid-environment-core.txt"), "PASS: room temperature, topology remap, gas propagation/ventilation, time intervals, independent light, module and gas-data extension.\n");
            Debug.Log("GRID_ENVIRONMENT_CORE=PASS; scenarios=5");
        }

        public static void ConfigurePlacementAndVerify()
        {
            RequireBatch();
            GridPlacementTests.MultiCellFailureLeavesNoPartialState();
            GridPlacementTests.FootprintOwnershipAndLayers();
            GridPlacementTests.SupportAndRemovalProtectRemainingPlacements();
            GridPlacementTests.AttachmentsAndBoundaryOrientation();
            EditorSceneManager.OpenScene(ScenePath);
            var target = SceneManager.GetActiveScene().GetRootGameObjects()
                .Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
            var document = target.GetComponent<UIDocument>();
            if (document == null) document = target.gameObject.AddComponent<UIDocument>();
            const string panelPath = "Assets/Settings/World/GridSandboxPanel.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(1280, 720);
                AssetDatabase.CreateAsset(panel, panelPath);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/Scripts/World/Presentation/GridSandbox.tss");
            Assert.That(panel.themeStyleSheet, Is.Not.Null);
            document.panelSettings = panel;
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/Scripts/World/Presentation/GridSandbox.uxml");
            Assert.That(document.visualTreeAsset, Is.Not.Null);
            var tools = target.GetComponent<GridSandboxTools>();
            if (tools == null) tools = target.gameObject.AddComponent<GridSandboxTools>();
            SetReference(tools, "host", target); SetReference(tools, "document", document);
            EditorUtility.SetDirty(panel);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            Assert.That(EditorSceneManager.SaveScene(target.gameObject.scene), Is.True);
            AssetDatabase.SaveAssets();
            VerifySavedDefinition();
            File.WriteAllText(EvidencePath("grid-placement-core.txt"), "PASS: atomic multicell placement, independent layers, immutable shape, support/removal, attachments, boundary orientation; sandbox UI authored.\n");
            Debug.Log("GRID_PLACEMENT_CORE=PASS; scenarios=4");
        }

        static GridSandboxVerification()
        {
            EditorApplication.update += ObservePlay;
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (SessionState.GetBool(ActiveKey, false)
                    && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                    error = message + "\n" + stack;
            };
        }

        public static void CreateAndVerify()
        {
            RequireBatch();
            GridCoreTests.BoundsRejectNegativeAndUpperEdges();
            GridCoreTests.InvalidDefinitionsFailWithoutClamping();
            GridCoreTests.FloorPitchAndNegativeCoordinatesAreNotRoundedOrClamped();
            GridCoreTests.TranslatedRotatedScaledCentersRoundTrip();
            GridCoreTests.InvalidMappingAndWorldPointFailExplicitly();
            GridCoreTests.WorldsOwnIndependentStateAndCoordinateIdentity();

            // Creation is explicit and refuses to overwrite a designer's scene or definitions.
            const string settings = "Assets/Settings/World";
            if (File.Exists(ScenePath) || AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(settings + "/GridSandbox.asset") != null)
                throw new InvalidOperationException("Grid sandbox already exists; verify it without recreating assets.");
            Directory.CreateDirectory(settings);
            Directory.CreateDirectory("Assets/Scenes");
            AssetDatabase.Refresh();
            var definition = ScriptableObject.CreateInstance<GridDefinitionSO>();
            AssetDatabase.CreateAsset(definition, settings + "/GridSandbox.asset");
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null, "URP unlit shader is required.");
            var lines = new Material(shader) { name = "Grid Lines" };
            lines.SetColor("_BaseColor", new Color(0.32f, 0.62f, 0.68f));
            var selected = new Material(shader) { name = "Grid Selection" };
            selected.SetColor("_BaseColor", new Color(0.95f, 0.60f, 0.13f));
            selected.SetFloat("_Cull", 0);
            AssetDatabase.CreateAsset(lines, settings + "/GridLines.mat");
            AssetDatabase.CreateAsset(selected, settings + "/GridSelection.mat");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            definition = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(settings + "/GridSandbox.asset");
            Assert.That(definition, Is.Not.Null, "Reload authored definition after changing scenes.");
            var camera = new GameObject("World Camera", typeof(Camera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            // Sandbox materials and UI use SDR colors; render directly to the ordinary color target.
            camera.allowHDR = false;
            camera.orthographicSize = 5.7f;
            camera.transform.position = new Vector3(6, 4.5f, -10);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(49, 77, 121, 255);
            var root = new GameObject("Grid World");
            var view = root.AddComponent<GridView>();
            var input = root.AddComponent<GridSelectionInput>();
            var behaviour = root.AddComponent<GridWorldBehaviour>();
            SetReference(view, "lineMaterial", lines);
            SetReference(view, "selectionMaterial", selected);
            SetReference(behaviour, "definition", definition);
            SetReference(behaviour, "view", view);
            SetReference(behaviour, "selectionInput", input);
            SetReference(behaviour, "worldCamera", camera);
            Assert.That(EditorSceneManager.SaveScene(scene, ScenePath), Is.True);
            AssetDatabase.SaveAssets();
            VerifySavedDefinition();
            File.WriteAllText(EvidencePath("grid-core.txt"), "PASS: 6 public-behavior NUnit assertion scenarios; new scene authored with Editor API.\n");
            Debug.Log("GRID_SANDBOX_CORE=PASS; scenarios=6");
        }

        public static void RepairSceneDefinition()
        {
            RequireBatch();
            EditorSceneManager.OpenScene(ScenePath);
            var target = SceneManager.GetActiveScene().GetRootGameObjects()
                .Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
            var data = new SerializedObject(target);
            Assert.That(data.FindProperty("definition").objectReferenceValue, Is.Null,
                "This repair only fills the known missing reference; it does not replace an assigned definition.");
            var definition = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            SetReference(target, "definition", definition);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            Assert.That(EditorSceneManager.SaveScene(target.gameObject.scene), Is.True);
            VerifySavedDefinition();
            File.WriteAllText(EvidencePath("grid-scene-repair.txt"), "PASS: definition reference saved and reloaded.\n");
        }

        private static void VerifySavedDefinition()
        {
            EditorSceneManager.OpenScene(ScenePath);
            var target = SceneManager.GetActiveScene().GetRootGameObjects()
                .Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
            var savedDefinition = new SerializedObject(target).FindProperty("definition").objectReferenceValue;
            Assert.That(savedDefinition, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(savedDefinition), Is.EqualTo("Assets/Settings/World/GridSandbox.asset"));
        }

        public static void PrepareAuthoredContent()
        {
            RequireBatch();
            WorldContentAssetSetup.GenerateAndVerify();
            WorldAuthoringVerification.PassageAssets();
            WorldAuthoringVerification.ConstructionAssets();
            WorldResidentAssetSetup.GenerateAndVerify();
            WorldBodyAssetSetup.GenerateAndVerify();
            WorldAuthoringVerification.DefenseAssets();
            DungeonStory.Tests.WorldContracts.WorldContentContractTests.Verify();
            DungeonStory.Tests.WorldContracts.ConstructionAccessTests.Verify();
            DungeonStory.Tests.WorldContracts.ConsumerDemandTests.Verify();
            File.WriteAllText(EvidencePath("authored-content.txt"), "PASS: scene catalog, typed references, kiln, fluid lots, navigation, staged work, hauling, stock requests and save/restore.\n");
        }

        public static void VerifyResidentRumors()
        {
            RequireBatch();
            DungeonStory.Tests.WorldContracts.ResidentRumorTests.Verify();
            File.WriteAllText(EvidencePath("resident-rumors.txt"),
                "PASS: witnessed plunder, interrupted play and conversation, relay and duplicate, reload, recent 20 meals, and participant-only distress.\n");
        }

        public static void RunWorldAuditReview()
        {
            RequireBatch();
            DungeonStory.Tests.WorldContracts.RuntimeAuditTests.VerifyAdditionalCommandHistories();
            var reviewSeeds = new System.Random(110619);
            for (int i = 0; i < 24; i++)
                DungeonStory.Tests.WorldContracts.RuntimeAuditTests.InventoryBalancesAcrossInterleavedCommands(reviewSeeds.Next());
            DungeonStory.Tests.WorldContracts.WorldPublicContractTests.OversizedUtf8SavePreservesPreviousFile();
            File.WriteAllText(EvidencePath("world-audit-review.txt"),
                "PASS: two independent sets of 24 command histories, 128 commands each; oversized UTF-8 replacement preserved the previous save.\n");
        }

        private static bool RaidScheduleOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_SCHEDULE") == "1";

        private static bool RuntimeOwnershipOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RUNTIME_OWNERSHIP") == "1";

        private static bool HaulBookingOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HAUL_BOOKING") == "1";

        private static bool PlayAffinityOnly =>
            System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PLAY_AFFINITY") == "1";

        public static void RequestPlay()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WEAPON_CORE_ONLY") == "1")
            { VerifyWeaponCoreForBatch(); return; }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EQUIPMENT_CORE_ONLY") == "1")
            { VerifyEquipmentCoreForBatch(); return; }
            RequireBatch();
            if(GuerillaContainersOnly) GuerillaContainerContentAuthoring.Run();
            if(CapitalSupplyOnly && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAPITAL_AUTHOR")=="1") CapitalSupplyContentAuthoring.Configure();
            if(CampaignProgressOnly&&System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAMPAIGN_REGRESSIONS")=="1") VerifyCampaignContracts();
            if((CampaignProgressOnly || FortRecruitmentOnly || CapitalSupplyOnly || GuerillaContainersOnly)&&System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_CAMPAIGN_PLAYERS")=="1") GridRenderedPlayerBuild.RefreshCampaignPlayersForBatch();
            if (FireOnly)
            {
                WorldFireAssetSetup.EnsureAssets();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_EXPOSURE") == "1")
                {
                    WorldFireExposureAssetSetup.ConfigureForBatch();
                    if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                        throw new InvalidOperationException("Published content identity append menu is unavailable.");
                }
                BeginSceneVerification(); return;
            }
            if (CultivationOnly || AutomaticProductionOnly || OutfittingOnly || ArchitectureFixesOnly || TacticsOnly || CharacterOrdersOnly) { BeginSceneVerification(); return; }
            if (WeaponEffectsOnly) { WorldWeaponEffectsAssetSetup.EnsureAssets(); BeginSceneVerification(); return; }
            if (WeaponOnly) { WorldEquipmentAssetSetup.EnsureAssets(); WorldWeaponAssetSetup.EnsureAssets(); WorldWeaponAppearanceAssetSetup.EnsureAssets(); BeginSceneVerification(); return; }
            if (EquipmentOnly) { WorldEquipmentAssetSetup.EnsureAssets(); BeginSceneVerification(); return; }
            if (NeighborPatronsOnly && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NEIGHBOR_AUTHORING") == "1") GridSandboxSetup.SetupNeighborPatronsForBatch();
            if (RaidScheduleOnly || ProductionOrdersOnly || BuffetPlanOnly || HaulBookingOnly || RuntimeOwnershipOnly || PlayAffinityOnly || ConversationEmoteOnly || HouseholdNightsOnly || FamilyPlanningOnly || AffairsOnly || ChildbirthOnly || ChildcareOnly || FamilyPlayOnly || ResearchOnly || CaravanOnly || ExpeditionOnly || GuardLifeOnly)
            {
                BeginSceneVerification();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_HAUL_FILM") == "1")
            {
                MixedHaulCapture.Run();
                return;
            }
            GridCoreTests.WorldAssembliesKeepWriteAccessWithTheirOwners();
            VerifyPersistence();
            VerifyResidentRumors();
            GridNavigationTests.HorizontalDoorsAndBlockedCells();
            GridNavigationTests.WeightedLinksReachabilityAndPermissions();
            GridNavigationTests.SearchAndExecutionUseTheRequestingMoversPolicy();
            GridNavigationTests.OptionalChannelCostsCombineAndChangeTheChosenRoute();
            GridMoverPolicyTests.SavedPolicyRoundTripsCapabilitiesAndUnboundedCosts();
            GridNavigationTests.EnvironmentCostsAndNoThermalPortals();
            File.WriteAllText(EvidencePath("navigation-policy.txt"), "PASS: mover-specific occupancy, path and step costs, access and revoked links, changed doors and heat; optional channel costs compose and change the route.\n");
            GridGasHalfLifeTests.DefaultAndCustomHalfLivesWorkInSparseAndDenseFields();
            GridGasHalfLifeTests.TimePartitionSourcesAndVentilationCompose();
            GridGasHalfLifeTests.SaveRestoresHalfLifeAndMigratesOldDefinitions();
            GridGasHalfLifeTests.InvalidHalfLifeIsRejectedBeforePublishing();
            File.WriteAllText(EvidencePath("gas-half-life-core.txt"), "PASS: default/custom half-life; sparse/dense diffusion; time partition; source/ventilation; v2 save/disabled and v1 migration; invalid definition rejection.\n");
            GridLocalEnvironmentTests.LocalRoomsPreserveUnrelatedStateAndSurviveRepeatedSplitMerge();
            GridLocalEnvironmentTests.MixedEditsMatchCellConnectivity();
            GridLocalEnvironmentTests.SealedGasConservesMassAcrossSparseDenseAndLegacyRestore();
            GridLocalEnvironmentTests.VentilationAndOutdoorExchangeStopWhenClosedOrRemoved();
            GridLocalEnvironmentTests.SparseFrontierTracksDoorChangesAndLightRemaps();
            File.WriteAllText(EvidencePath("environment-local-core.txt"), "PASS: local room ownership/temperature/save; sealed gas conservation; ventilation stop/start and exterior door; sparse frontier and light remap.\n");
            GridEnvironmentExpansionTests.BoundaryBatchValidatesFinalSupportAndRejectsWholeFailure();
            GridEnvironmentExpansionTests.DependenciesAndChannelRevisionsAreIndependent();
            GridEnvironmentExpansionTests.DoorDemolitionSourcesAndVentilationWorkTogether();
            GridEnvironmentExpansionTests.SavedDefinitionDefaultsAndFailuresAreExplicit();
            File.WriteAllText(EvidencePath("environment-expansion-core.txt"), "PASS: atomic batch/final support; dependencies/channel revisions; door-demolition-multiple sources-ventilation at two deltas; metadata/save compatibility.\n");
            VerifyEnvironment();
            GridEnvironmentDebugTests.IncrementsAreImmediateBoundedAndDoNotCreateSources();
            GridEnvironmentDebugTests.CachedGasEdgesTrackDoorAndExteriorChanges();
            GridEnvironmentDebugTests.DenseGasPublishesLateChangesTogether();
            GridEnvironmentDebugTests.CachedLightingPreservesTransmissionAndChangedInputs();
            GridEnvironmentDebugTests.LightingPublishesWithCurrentWallsAndWeightedInputs();
            File.WriteAllText(EvidencePath("environment-debug-core.txt"), "PASS: +1/+10/+100, limits/rejection; cached gas topology; lighting transfer, input and room invalidation.\n");
            BeginSceneVerification();
        }

        private static void BeginSceneVerification()
        {
            Assert.That(File.Exists(ScenePath), Is.True);
            EditorSceneManager.OpenScene(ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetFloat(ActiveKey + ".start", (float)EditorApplication.timeSinceStartup);
            EditorApplication.isPlaying = true;
        }

        private static void VerifyRuntimeOwnership()
        {
            GridCoreTests.WorldAssembliesKeepWriteAccessWithTheirOwners();
            DungeonStory.Tests.WorldContracts.BuildSiteOwnershipTests.OnlyAvailableMaterialAndQualifiedLabourCanCompleteAStage();
            DungeonStory.Tests.WorldContracts.FacilityNetworkContractTests.RotatedPortRejectsOverlapAndSuppliesItsConnectedLoad();
            HaulReservationVerification.RunForBatch();
            DungeonStory.Tests.WorldContracts.StagedConstructionTests.Verify();
            DungeonStory.Tests.WorldContracts.ConstructionAccessTests.Verify();
            DungeonStory.Tests.WorldContracts.WorldContentContractTests.Verify();
            DungeonStory.Tests.WorldContracts.FacilityAuthorityTests.Verify();
            DungeonStory.Tests.WorldContracts.ResearchContractTests.StandaloneResearchProviderClaimsOnlyItsDeclaredDuty();
            DungeonStory.Tests.WorldContracts.ResidentPhysiologyTests.Verify();
            DungeonStory.Tests.WorldContracts.ResidentPartnershipTests.LegacyHouseholdSeparatesMarriageFromSharedMembership();
            Debug.Log("WORLD_OWNERSHIP=PASS construction, hauling, facility networks and authored content");
            File.WriteAllText(EvidencePath("asmdef-boundaries.txt"),
                "PASS: valid shelf and independent restock restore; invalid stock/target rejection; raid inventory authority; typed haul and v52 restore; station provider; physiology; household; authored facility/gas validation.\n");
            DungeonStory.Tests.WorldContracts.AutoWorkTests.Verify();
            DungeonStory.Tests.WorldContracts.BuffetPlanTests.TwoCooksStopAtTheSelectedCountersTargetAfterReload();
            DungeonStory.Tests.WorldContracts.WorkPerformanceContractTests.Verify();
            VerifyCharacterPerformance();
            DungeonStory.Tests.WorldContracts.MedicalOperationTests.Verify();
            Debug.Log("WORLD_OWNERSHIP=PASS work, stock, actor performance and medicine");
            DungeonStory.Tests.WorldContracts.DefenseAreaContractTests.Verify();
            DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.Verify();
            DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.Verify();
            DungeonStory.Tests.WorldContracts.CaptivityContractTests.Verify();
            Debug.Log("WORLD_OWNERSHIP=PASS defense, custody, patronage and role transfer");
            GridEnvironmentTests.RoomHeatVolumeMergeSplitAndPendingEnergy();
            DungeonStory.Tests.WorldContracts.BodyAgingContractTests.Verify();
            DungeonStory.Tests.WorldContracts.ResidentPartnershipTests.BothPartnersMustAcceptDatingAndMarriage();
            DungeonStory.Tests.WorldContracts.ResidentAffairTests.Verify();
            DungeonStory.Tests.WorldContracts.ShopTransactionTests.RebuiltCheckoutStartsWithNoSalesAfterFileReload();
            DungeonStory.Tests.WorldContracts.ShopTransactionTests.ACheckoutResumesWithoutTakingStockOrPaymentTwice();
            DungeonStory.Tests.WorldContracts.RestaurantContractTests.AReservedMealSurvivesCookingDeliveryAndPaymentAcrossReload();
            DungeonStory.Tests.WorldContracts.ResearchContractTests.ResearchersHandOffAndUnlockRealConstructionAndProduction();
            DungeonStory.Tests.WorldContracts.DefenseContractTests.CompletedTowerSelectsNearestAndPreservesWoundsAndCooldown();
            Debug.Log("WORLD_OWNERSHIP=PASS room heat, aging, courtship, sales, research handoff and target selection");
        }

        private static void VerifyCharacterPerformance()
        {
            var results = new System.Collections.Generic.List<string>();
            var failures = new System.Collections.Generic.List<Exception>();
            foreach (Action check in new Action[] {
                DungeonStory.Tests.WorldContracts.CharacterPerformanceTests.Verify,
                DungeonStory.Tests.WorldContracts.ResidentPerformanceTests.Verify,
                DungeonStory.Tests.WorldContracts.DerivedActionTests.Verify,
                DungeonStory.Tests.WorldContracts.ConstructionAccessTests.GathererPerformanceSurvivesHandoffAndReload })
            {
                try { check(); results.Add("PASS " + check.Method.DeclaringType.Name + "." + check.Method.Name); }
                catch (Exception e) { failures.Add(e); results.Add(e.ToString()); }
            }
            File.WriteAllLines(EvidencePath("character-performance.txt"), results);
            if (failures.Count != 0) throw new AggregateException(failures);
        }

        private static void ObservePlay()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".start", 0) > 120)
                    throw new TimeoutException("Grid sandbox Play verification did not finish.");
                if (!EditorApplication.isPlaying || Time.frameCount < nextFrame) return;
                if (phase == 0)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects()
                        .Select(go => go.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
                    if (host.World == null) return;
                    if (FireOnly) { BeginFireCapture(); return; }
                    if (CultivationOnly) { BeginCultivationCapture(); return; }
                    if (FamilyPlanningOnly) { BeginFamilyPlanningCapture(); return; }
                    if (AffairsOnly) { BeginAffairCapture(); return; }
                    if (ChildbirthOnly) { BeginChildbirthCapture(); return; }
                    if (ChildcareOnly) { BeginChildcareCapture(); return; }
                    if (FamilyPlayOnly) { BeginFamilyPlayCapture(); return; }
                    if (ResearchOnly) { BeginResearchCapture(); return; }
                    if (GuardLifeOnly) { guardLifeCapture = CaptureGuardLife(); phase = 854; return; }
                    if (ExpeditionOnly) { BeginExpeditionCapture(); return; }
                    if (CaravanOnly) { BeginCaravanCapture(); return; }
                    if (HouseholdNightsOnly) { BeginHouseholdNightCapture(); return; }
                    if (ConversationEmoteOnly)
                    {
                        if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PARTNERSHIPS") == "1")
                        {
                            DungeonStory.Tests.WorldContracts.ResidentPartnershipTests.Verify();
                            File.WriteAllLines(EvidencePath("debug-timeline.txt"), ResidentPartnershipWindow.VerifyControls());
                            File.WriteAllText(EvidencePath("partnerships.txt"), "PASS: dating, marriage, household, individual journals, reloading, exclusive partners.");
                        }
                        conversationEmoteChecks = VerifyConversationEmote();
                        phase = 843;
                        return;
                    }
                    if (PlayAffinityOnly)
                    {
                        DungeonStory.Tests.WorldContracts.ResidentPlayPartnerTests.Verify();
                        DungeonStory.Tests.WorldContracts.ResidentRumorTests.OnlyWitnessesKnowUntilAConversationFinishes();
                        Finish(true, "PLAY_AFFINITY=PASS distance, saved affinity, busy and unreachable neighbours, paired credit, interruption and conversation.");
                        return;
                    }
                    if (RaidScheduleOnly)
                    {
                        DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.Verify();
                        DungeonStory.Tests.WorldContracts.RaidSceneTests.Verify(host);
                        Finish(true, "RAID_SCHEDULE=PASS evacuation, preserved arrival interval, reopening, checkout and toolbar");
                        return;
                    }
                    if (RuntimeOwnershipOnly)
                    {
                        VerifyRuntimeOwnership();
                        if (!ProductionOrdersOnly && !BuffetPlanOnly && !HaulBookingOnly)
                        {
                            Finish(true, "World ownership and authored world regression suites passed in Unity Play.");
                            return;
                        }
                    }
                    if (HaulBookingOnly)
                    {
                        HaulReservationVerification.RunForBatch();
                        DungeonStory.Tests.WorldContracts.AutoWorkTests.Verify();
                        DungeonStory.Tests.WorldContracts.BuffetPlanTests.TwoCooksStopAtTheSelectedCountersTargetAfterReload();
                        Debug.Log("HAUL_SHARED_CONSUMERS=PASS resident work and buffet cooking");
                        Finish(true, "Construction and facility delivery reservations passed in Unity Play.");
                        return;
                    }
                    if (ProductionOrdersOnly || BuffetPlanOnly)
                    {
                        capturedPanel = host.GetComponent<UIDocument>().panelSettings;
                        previousUiTarget = capturedPanel.targetTexture;
                        uiTarget = new RenderTexture(1920, 1080, 24);
                        uiTarget.Create();
                        capturedPanel.targetTexture = uiTarget;
                        if (ProductionOrdersOnly) BeginProductionOrderChecks();
                        else BeginBuffetPlanChecks();
                        return;
                    }
                    VerifyCharacterPerformance();
                    DungeonStory.Tests.WorldContracts.BodyAgingContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.HealthBodyContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.SharedRuleContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.MedicalOperationTests.Verify();
                    DungeonStory.Tests.WorldContracts.WoundMendingContractTests.Verify();
                    File.WriteAllText(EvidencePath("health-contracts.txt"),
                        "PASS: BodyAgingContractTests, HealthBodyContractTests, MedicalOperationTests, WoundMendingContractTests.\n");
                    DungeonStory.Tests.WorldContracts.WorldContentSceneTests.Verify(host);
                    DungeonStory.Tests.WorldContracts.ResidentRoutineSceneTests.Verify(host);
                    DungeonStory.Tests.WorldContracts.RaidSceneTests.Verify(host);
                    File.WriteAllText(EvidencePath("raid-toolbar.txt"), "PASS: selected objectives and targets, rejected an incompatible target, showed both warnings before deployment, inspected core damage and a retreating wood carrier, and displayed escaped loot.\n");
                    DungeonStory.Tests.WorldContracts.ResidentPersistenceTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentPlayPartnerTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentEscapeNavigationTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentEvacuationTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentSelfCareTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentMoodTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentNeedTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentTraitTests.Verify();
                    DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.Verify();
                    DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.DefenseContractTests.AVisitingScoutResumesWalkingWhenItsLegIsTreated();
                    DungeonStory.Tests.WorldContracts.DefenseContractTests.ScoutSlowsWhenEnteringShallowWater();
                    DungeonStory.Tests.WorldContracts.DefenseContractTests.StairTraversalUsesTheAuthoredDurationAndScoutPace();
                    DungeonStory.Tests.WorldContracts.DefenseContractTests.TransportLinksKeepTheirConfiguredDuration();
                    DungeonStory.Tests.WorldContracts.WorldContentContractTests.RotatedWorklightPreviewMatchesInstalledPowerConnection();
                    DungeonStory.Tests.WorldContracts.ShopTransactionTests.Verify();
                    DungeonStory.Tests.WorldContracts.ShelfOfferSceneTests.Verify(host);
                    DungeonStory.Tests.WorldContracts.RestaurantContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.AutoWorkTests.Verify();
                    File.WriteAllText(EvidencePath("resident-auto-work.txt"), "PASS: simultaneous kitchens, mixed job priorities, exclusive staffing, save and checkout.\n");
                    File.WriteAllText(EvidencePath("shared-game-rules.txt"), "PASS: rescuer permissions, temperature bounds and RNG replay, admission and surgery checks, walking times and portal positions, rotated power ports and cook assignment.\n");
                    DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.Verify();
                    DungeonStory.Tests.WorldContracts.RestockBeltTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentBodyTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentPhysiologyTests.Verify();
                    DungeonStory.Tests.WorldContracts.WorkPerformanceContractTests.Verify();
                    DungeonStory.Tests.WorldContracts.ResidentNutritionTests.Verify();
                    DungeonStory.Tests.WorldContracts.LocalCombatInjuryTests.Verify();
                    File.WriteAllText(EvidencePath("functional-capacities.txt"),
                        "PASS: a real combat hit produced a local injury; body capacity affected construction work while assigned loads were preserved; version 29 saves restored. Captivity covered walking, carrying, interruption and recovery.\n");
                    DungeonStory.Tests.WorldContracts.ResidentBurdenTests.Verify();
                    File.WriteAllText(EvidencePath("resident-burdens.txt"), "PASS: hunger damages the stomach below 20% satisfaction, food resolves acute loss, lasting starvation damage survives reload and treatment, and water and treatment have independent effects on the kidneys. Invalid burden saves were rejected.\n");
                    File.WriteAllText(EvidencePath("resident-body.txt"), "PASS: loaded carriers respond to injury and treatment, six-leg and unpaired plans use authored capacities, dormant wounds survive slot reordering, severed branches stay missing, invalid saves are rejected and v10 workers receive healthy bodies.\n");
                    File.WriteAllText(EvidencePath("resident-needs.txt"), "PASS: drinking consumes stocked water, independent authored needs restore by ID, version 9 hunger migration.\n");
                    File.WriteAllText(EvidencePath("resident-mood.txt"), "PASS: naturally divergent residents with equal hunger and physical cargo, episode reservations and two consumed portions, gas interruption, reload, v8, rejected bad mood data, separate authored mood-only cause.\n");
                    File.WriteAllText(EvidencePath("resident-self-care.txt"), "PASS: no meal or blocked route preserves construction, cargo delivered before eating, reservation restored, gas preempts, meal consumed once and work resumes.\n");
                    File.WriteAllText(EvidencePath("resident-evacuation.txt"), "PASS: interrupted meal and freight, second resident fulfils the released order, refuge replanning, hysteresis, authored room heat response and recovery after reload.\n");
                    File.WriteAllText(EvidencePath("residents.txt"), "PASS: the construction menu lists beds, toilets and washbasins. The resident inspector shows six needs. Sandbox enrollment, meals, paired chase, save recovery and legacy dispatch passed.\n");
                    File.WriteAllText(EvidencePath("authored-scene.txt"), "PASS: authored facilities, harvest source and gas overlay available through the live scene toolbar.\n");
                    Assert.That(host.World.Grid.CellCount, Is.EqualTo(108));
                    Assert.That(host.Coordinates.CellHeight, Is.EqualTo(1));
                    renderTarget = new RenderTexture(Screen.width, Screen.height, 24);
                    renderTarget.Create();
                    host.WorldCamera.targetTexture = renderTarget;
                    capturedPanel = host.GetComponent<UIDocument>().panelSettings;
                    previousUiTarget = capturedPanel.targetTexture;
                    uiTarget = new RenderTexture(Screen.width, Screen.height, 24);
                    uiTarget.Create();
                    var previousTarget = RenderTexture.active;
                    RenderTexture.active = uiTarget; GL.Clear(true, true, Color.black); RenderTexture.active = previousTarget;
                    capturedPanel.targetTexture = uiTarget;
                    // The isolated desktop cannot focus a Game View. Route only this
                    // process's queued test device through Play input without saving settings.
                    previousInputSettings = InputSystem.settings;
                    verificationInputSettings = Object.Instantiate(previousInputSettings);
                    verificationInputSettings.editorInputBehaviorInPlayMode =
                        InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    verificationInputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    InputSystem.settings = verificationInputSettings;
                    simulatedMouse = InputSystem.AddDevice<Mouse>("GridVerificationMouse");
                    Vector3 screen = host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(new CellCoord(4, 1)));
                    InputSystem.QueueStateEvent(simulatedMouse,
                        new MouseState { position = new Vector2(screen.x, screen.y) }.WithButton(MouseButton.Left));
                    nextFrame = Time.frameCount + 6;
                    phase = 1;
                }
                else if (phase == 1)
                {
                    Assert.That(host.Selection.SelectedCell, Is.EqualTo(new CellCoord(4, 1)),
                        $"Input action must select the cell. deviceEnabled={simulatedMouse.enabled}, pressed={simulatedMouse.leftButton.isPressed}, position={simulatedMouse.position.ReadValue()}");
                    CaptureAndCheckPixels();
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(-1, 0))), Is.False);
                    Assert.That(host.Selection.SelectedCell, Is.Null, "Outside click must clear selection, not clamp to an edge.");
                    SelectTool("wide");
                    QueueCell(new CellCoord(2, 0), false);
                    phase = 2; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 2)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    phase = 3; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 3)
                {
                    Assert.That(host.World.Grid.GetPlacements(new CellCoord(2, 0)).Count, Is.EqualTo(1), "UI tool + pointer must place.");
                    Assert.That(host.World.Grid.GetPlacements(new CellCoord(3, 0)).Count, Is.EqualTo(1), "Both cells are occupied.");
                    SelectTool("single"); QueueCell(new CellCoord(2, 1), false);
                    phase = 4; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 4)
                {
                    QueueCell(new CellCoord(2, 1), true);
                    phase = 5; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 5)
                {
                    Assert.That(host.World.Grid.GetPlacements(new CellCoord(2, 1)).Count, Is.EqualTo(1));
                    SelectTool("remove"); QueueCell(new CellCoord(2, 0), false);
                    phase = 6; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 6)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    phase = 7; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 7)
                {
                    Assert.That(host.GetComponent<GridSandboxTools>().LastFailure, Is.EqualTo(GridFailure.WouldRemoveSupport));
                    Assert.That(host.World.Grid.Placements.Count, Is.EqualTo(2));
                    Assert.That(host.GetComponent<UIDocument>().rootVisualElement.Q<Label>("status").text, Does.Contain("WouldRemoveSupport"));
                    // Restore selection to the original sample for the pixel assertion.
                    host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(4, 1)));
                    phase = 8; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 8)
                {
                    CaptureAndCheckPixels();
                    Assert.That(Resources.FindObjectsOfTypeAll<Mesh>().Single(m => m.name == "World Grid Placements").vertexCount, Is.EqualTo(12));
                    GridEnvironmentTests.Edge(host.World, 9, 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
                    GridEnvironmentTests.Edge(host.World, 10, 2, BoundaryAxis.Vertical, BoundaryKind.Wall);
                    GridEnvironmentTests.Edge(host.World, 9, 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
                    GridEnvironmentTests.Edge(host.World, 9, 3, BoundaryAxis.Horizontal, BoundaryKind.Roof);
                    SelectTool("heater"); QueueCell(new CellCoord(9, 2), false);
                    phase = 9; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 9)
                {
                    QueueCell(new CellCoord(9, 2), true);
                    phase = 10; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 10)
                {
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(1));
                    Assert.That(host.EnvironmentInputs.GetSource(0).Cell, Is.EqualTo(new CellCoord(9, 2)));
                    host.World.Environment.TrySample(new CellCoord(9, 2), out var sample);
                    temperatureBefore = sample.Temperature; environmentBefore = host.World.Environment.Revision;
                    SelectTool("speed4", false);
                    Assert.That(host.SimulationSpeed, Is.EqualTo(4));
                    phase = 11;
                }
                else if (phase == 11)
                {
                    host.World.Environment.TrySample(new CellCoord(9, 2), out var sample);
                    if (sample.Temperature <= temperatureBefore) return;
                    Assert.That(sample.Temperature, Is.GreaterThan(temperatureBefore), "Live clock and UI source must warm the selected cell.");
                    SelectTool("pause", false);
                    phase = 12; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 12)
                {
                    Assert.That(host.GetComponent<UIDocument>().rootVisualElement.Q<Label>("environment").text, Does.Contain("Air quality"));
                    CaptureUi();
                    SelectTool("place-mover"); QueueCell(new CellCoord(7, 0), false);
                    phase = 13; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 13)
                {
                    QueueCell(new CellCoord(7, 0), true);
                    phase = 14; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 14)
                {
                    Assert.That(host.GetComponent<GridNavigationView>().CurrentCell, Is.EqualTo(new CellCoord(7, 0)));
                    Assert.That(host.World.TryChangeBoundary(new BoundaryCoord(8, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor), out _, out _), Is.True);
                    SelectTool("move-to"); QueueCell(new CellCoord(9, 0), false);
                    phase = 15; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 15)
                {
                    QueueCell(new CellCoord(9, 0), true);
                    phase = 16; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 16)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    Assert.That(mover.Route.Status, Is.EqualTo(DungeonStory.World.Navigation.PathStatus.Success));
                    Assert.That(mover.Route.Cost, Is.EqualTo(400));
                    Assert.That(mover.CurrentCell, Is.EqualTo(new CellCoord(7, 0)), "Paused mover must not advance.");
                    SelectTool("speed4", false); phase = 17;
                }
                else if (phase == 17)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    if (mover.IsMoving) return;
                    Assert.That(mover.Status, Is.EqualTo("Arrived"));
                    Assert.That(mover.CurrentCell, Is.EqualTo(new CellCoord(9, 0)));
                    Assert.That(host.World.Grid.GetBoundary(new BoundaryCoord(8, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.OpenDoor));
                    host.SetSimulationSpeed(0);
                    phase = 18; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 18)
                {
                    CaptureAndCheckPixels("grid-route.png", false); CaptureUi();
                    host.GetComponent<GridNavigationView>().MoveTo(new CellCoord(10, 0));
                    Assert.That(host.World.TryChangeBoundary(new BoundaryCoord(10, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
                    host.SetSimulationSpeed(4); phase = 19; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 19)
                {
                    Assert.That(host.GetComponent<GridNavigationView>().Status, Is.EqualTo("Route invalidated"));
                    Assert.That(host.GetComponent<GridNavigationView>().CurrentCell, Is.EqualTo(new CellCoord(9, 0)));
                    host.SetSimulationSpeed(0);
                    Assert.That(host.World.TryChangeBoundary(new BoundaryCoord(11, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
                    SelectTool("portal"); QueueCell(new CellCoord(9, 0), false);
                    phase = 20; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 20)
                {
                    QueueCell(new CellCoord(9, 0), true);
                    phase = 21; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 21)
                {
                    Assert.That(host.World.Navigation.Links.Count, Is.Zero, "First click only chooses link start.");
                    QueueCell(new CellCoord(11, 3), false);
                    phase = 22; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 22)
                {
                    QueueCell(new CellCoord(11, 3), true);
                    phase = 23; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 23)
                {
                    Assert.That(host.World.Navigation.Links.Count, Is.EqualTo(1), "Two actual cell clicks create the link.");
                    var path = host.GetComponent<GridNavigationView>().MoveTo(new CellCoord(11, 3));
                    Assert.That(path.Status, Is.EqualTo(DungeonStory.World.Navigation.PathStatus.Success));
                    Assert.That(path.Steps.Count, Is.EqualTo(1));
                    Assert.That(path.Steps[0].Kind, Is.EqualTo(DungeonStory.World.Navigation.TraversalKind.Portal));
                    host.SetSimulationSpeed(4); phase = 24;
                }
                else if (phase == 24)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    if (mover.IsMoving) return;
                    Assert.That(mover.CurrentCell, Is.EqualTo(new CellCoord(11, 3)));
                    Assert.That(mover.Status, Is.EqualTo("Arrived"));
                    SelectTool("smoke"); QueueCell(new CellCoord(5, 0), false);
                    phase = 25; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 25)
                {
                    QueueCell(new CellCoord(5, 0), true);
                    phase = 26; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 26)
                {
                    host.World.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(5, 0), out float origin);
                    host.World.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(6, 0), out float neighbor);
                    if (neighbor < 1 || origin < 8) return;
                    Assert.That(origin, Is.GreaterThan(neighbor), "Gas stays spatially graded within one room.");
                    Assert.That(host.GetComponent<GridGasOverlay>().VisibleCells, Is.GreaterThan(1));
                    host.SetSimulationSpeed(0); phase = 27; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 27)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    Assert.That(mover.PlaceMover(new CellCoord(5, 0), new TraversalPolicy(walkCost: 95)), Is.True);
                    Assert.That(mover.MoveTo(new CellCoord(8, 0)).Status, Is.EqualTo(DungeonStory.World.Navigation.PathStatus.Success));
                    host.SetSimulationSpeed(0); phase = 28; nextFrame = Time.frameCount + 1;
                }
                else if (phase == 28)
                {
                    host.SetSimulationSpeed(0);
                    var tools = host.GetComponent<GridSandboxTools>(); tools.SavePath = EvidencePath("sandbox.grid.gz");
                    var sharedCell = new CellCoord(5, 0);
                    var single = new[] { new CellCoord(0, 0) };
                    Assert.That(host.World.TryPlace(new PlacementRequest("kiln-a", new CellCoord(10, 0),
                        new Footprint(single, OccupancyLayer.Utility, providesSupport: true)), out _, out _), Is.True);
                    Assert.That(host.World.TryPlace(new PlacementRequest("load-above-kiln", new CellCoord(10, 1),
                        new Footprint(single, OccupancyLayer.Utility)), out _, out _), Is.True);
                    host.SetProducerOutputs("kiln-a", new[] { new EnvironmentSource(sharedCell, EnvironmentChannels.Smoke, 11) });
                    host.SetProducerOutputs("kiln-b", new[] { new EnvironmentSource(sharedCell, EnvironmentChannels.Smoke, 17) });
                    GridPersistenceTests.Noise noise = null;
                    host.World.RegisterEnvironmentModule(_ => noise = new GridPersistenceTests.Noise());
                    noise.Value = 23;
                    SelectTool("save", false);
                    Assert.That(tools.LastPersistenceError, Is.Null); Assert.That(File.Exists(tools.SavePath), Is.True);
                    var before = GridSandboxSaveFile.Read(tools.SavePath);
                    Assert.That(before.mover.hasGoal, Is.True, "Save an active movement intent.");
                    host.SetSimulationSpeed(4);
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(-30, 0));
                    Assert.That(host.World.TryPlace(new PlacementRequest("after-save", new CellCoord(10, 0),
                        new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Utility)), out _, out _), Is.True);
                    var abandoned = host.World;
                    SelectTool("load", false);
                    Assert.That(tools.LastPersistenceError, Is.Null);
                    Assert.That(host.World, Is.Not.SameAs(abandoned)); Assert.That(host.SimulationSpeed, Is.Zero);
                    Assert.That(host.World.Grid.TryGetPlacement("after-save", out _), Is.False);
                    Assert.That(host.World.Grid.Placements.Count, Is.EqualTo(before.world.placements.Length));
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(before.sources.Length));
                    Assert.That(host.World.Environment.Query.TryGetValue("noise", sharedCell, out float restoredNoise), Is.True);
                    Assert.That(restoredNoise, Is.EqualTo(23));
                    var runningInputs = host.EnvironmentInputs;
                    Assert.That(host.World.TryRemove("kiln-a", out _, out var failure), Is.False);
                    Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
                    Assert.That(host.EnvironmentInputs, Is.SameAs(runningInputs));
                    Assert.That(host.World.TryRemove("load-above-kiln", out _, out _), Is.True);
                    Assert.That(host.World.TryRemove("kiln-a", out _, out _), Is.True);
                    var surviving = Enumerable.Range(0, host.EnvironmentInputs.SourceCount).Select(host.EnvironmentInputs.GetSource).ToArray();
                    Assert.That(surviving.Any(s => s.ProducerId == "kiln-a"), Is.False);
                    Assert.That(surviving.Single(s => s.ProducerId == "kiln-b").Value, Is.EqualTo(17));
                    host.SetProducerOutputs("kiln-b", Array.Empty<EnvironmentSource>());
                    Assert.That(host.GetComponent<GridNavigationView>().IsMoving, Is.True);
                    Assert.That(host.GetComponent<GridNavigationView>().CaptureCheckpoint().policy.walkCost, Is.EqualTo(95));
                    host.World.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(5, 0), out float smoke);
                    Assert.That(smoke, Is.GreaterThan(0));
                    host.World.Environment.TrySample(new CellCoord(9, 2), out var sample); temperatureBefore = sample.Temperature;
                    // A structurally invalid load must keep the live world, input and movement.
                    string goodPath = tools.SavePath;
                    var bad = GridSandboxSaveFile.Read(goodPath); bad.world.width++;
                    string badPath = EvidencePath("invalid.grid.gz"); GridSandboxSaveFile.Write(badPath, bad);
                    var live = host.World; var inputs = host.EnvironmentInputs;
                    tools.SavePath = badPath; SelectTool("load", false);
                    Assert.That(tools.LastPersistenceError, Is.Not.Empty); Assert.That(host.World, Is.SameAs(live));
                    Assert.That(host.EnvironmentInputs, Is.SameAs(inputs)); Assert.That(host.GetComponent<GridNavigationView>().IsMoving, Is.True);
                    tools.SavePath = goodPath;
                    File.WriteAllText(EvidencePath("grid-save-size.txt"), "compressedBytes=" + new FileInfo(goodPath).Length + "; cells=" + host.World.Grid.CellCount + "\n");
                    SelectTool("speed4", false); phase = 29;
                }
                else if (phase == 29)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    if (mover.IsMoving) return;
                    Assert.That(mover.CurrentCell, Is.EqualTo((CellCoord?)new CellCoord(8, 0)));
                    host.World.Environment.TrySample(new CellCoord(9, 2), out var sample);
                    if (sample.Temperature <= temperatureBefore) return;
                    Assert.That(host.GetComponent<GridGasOverlay>().VisibleCells, Is.GreaterThan(0));
                    host.SetSimulationSpeed(0);
                    // Repeated replacement reuses bindings, with no duplicate source or input owners.
                    var tools = host.GetComponent<GridSandboxTools>();
                    Assert.That(tools.LoadCheckpoint(), Is.True, tools.LastPersistenceError);
                    Assert.That(tools.LoadCheckpoint(), Is.True, tools.LastPersistenceError);
                    host.SetProducerOutputs("kiln-a", Array.Empty<EnvironmentSource>());
                    host.SetProducerOutputs("kiln-b", Array.Empty<EnvironmentSource>());
                    host.GetComponent<GridGasOverlay>().ShowChannel("noise");
                    phase = 55; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 55)
                {
                    int audibleCells = 0;
                    for (int y = 0; y < host.World.Grid.Height; y++)
                    for (int x = 0; x < host.World.Grid.Width; x++)
                        if (host.World.Rooms.TryGetRoom(new CellCoord(x, y), out _)) audibleCells++;
                    var overlay = host.GetComponent<GridGasOverlay>();
                    Assert.That(overlay.VisibleCells, Is.EqualTo(audibleCells), "An extension can draw from per-cell samples.");
                    overlay.ShowChannel(EnvironmentChannels.Smoke);
                    phase = 30; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 30)
                {
                    string tool = debugClickIndex / 3 == 0 ? "debug-temperature" : debugClickIndex / 3 == 1 ? "debug-gas.smoke" : "debug-gas.toxic";
                    string channel = debugClickIndex / 3 == 0 ? EnvironmentChannels.Temperature : debugClickIndex / 3 == 1 ? EnvironmentChannels.Smoke : EnvironmentChannels.ToxicGas;
                    int amount = debugClickIndex % 3 == 0 ? 1 : debugClickIndex % 3 == 1 ? 10 : 100;
                    debugClickCell = debugClickIndex / 3 == 0 ? new CellCoord(9, 2) : new CellCoord(4, 0);
                    host.World.Environment.Query.TryGetValue(channel, debugClickCell, out float before);
                    expectedDebugApplied = Math.Min(channel == EnvironmentChannels.Temperature ? 80 : 100, before + amount) - before;
                    SelectTool(tool); SelectTool("debug-plus" + amount); QueueCell(debugClickCell, false);
                    phase = 31; nextFrame = Time.frameCount + 2;
                }
                else if (phase == 31)
                {
                    QueueCell(debugClickCell, true); phase = 32; nextFrame = Time.frameCount + 2;
                }
                else if (phase == 32)
                {
                    var tools = host.GetComponent<GridSandboxTools>();
                    Assert.That(tools.LastDebugFailure, Is.Null);
                    Assert.That(tools.LastDebugApplied, Is.EqualTo(expectedDebugApplied).Within(.0001));
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(2), "Debug clicks must not create continuous sources.");
                    debugClickIndex++;
                    if (debugClickIndex < 9) { phase = 30; return; }
                    QueueCell(debugClickCell, false); SelectTool("speed4", false); phase = 33; nextFrame = Time.frameCount + 8;
                }
                else if (phase == 33)
                {
                    host.World.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, new CellCoord(5, 0), out float neighbor);
                    if (neighbor <= 0) return;
                    host.SetSimulationSpeed(0); phase = 34; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 34)
                {
                    CaptureAndCheckPixels("grid-gas.png", false); CaptureUi();
                    var dataBefore = host.World.Grid.CellCount;
                    host.GetComponent<GridView>().enabled = false;
                    Assert.That(host.World.Grid.Contains(host.Coordinates.WorldToCell(host.Coordinates.GetCellCenterWorld(new CellCoord(11, 2)))), Is.True);
                    Assert.That(host.World.Grid.CellCount, Is.EqualTo(dataBefore));
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                    var small = new DungeonStory.World.Runtime.GridWorld(2, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
                    Assert.That(small.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, new CellCoord(0, 1), 10, out _, out _), Is.True);
                    host.ReplaceWorld(small, host.Coordinates);
                    phase = 35; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 35)
                {
                    Assert.That(host.GetComponent<GridGasOverlay>().VisibleCells, Is.EqualTo(1));
                    var wider = new DungeonStory.World.Runtime.GridWorld(3, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
                    Assert.That(wider.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, new CellCoord(2, 0), 80, out _, out _), Is.True);
                    host.ReplaceWorld(wider, host.Coordinates);
                    phase = 36; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 36)
                {
                    CaptureAndCheckPixels("grid-gas-cell.png", false, true);
                    var mesh = Resources.FindObjectsOfTypeAll<Mesh>().Single(m => m.name == "World Grid Gas");
                    Assert.That(mesh.vertexCount, Is.EqualTo(4));
                    var expected = host.transform.InverseTransformPoint(host.Coordinates.GetCellOriginWorld(new CellCoord(2, 0)) - host.Coordinates.Normal * .06f);
                    Assert.That(Vector3.Distance(mesh.vertices[0], expected), Is.LessThan(.0001f), "Same revision and mapping must still detect a resized replacement world.");
                    host.ReplaceWorld(new DungeonStory.World.Runtime.GridWorld(3, 2, new CellData(TerrainKind.Ground, CellArea.Interior)), host.Coordinates);
                    phase = 37; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 37)
                {
                    Assert.That(host.GetComponent<GridGasOverlay>().VisibleCells, Is.Zero);
                    Assert.That(Resources.FindObjectsOfTypeAll<Mesh>().Single(m => m.name == "World Grid Gas").vertexCount, Is.Zero);
                    host.GetComponent<GridView>().enabled = true;
                    host.ReplaceWorld(GridEnvironmentExpansionTests.CompoundWorld(), host.Coordinates);
                    host.SetEnvironmentInputs(GridEnvironmentExpansionTests.CompoundInputs());
                    host.SetSimulationSpeed(0); phase = 38; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 38)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<Button>("debug-gas.mist"), Is.Not.Null, "A registered gas must get a debug button without UI-specific code.");
                    SelectTool("debug-gas.mist"); SelectTool("batch-start", false); SelectTool("open-door");
                    compoundGridRevision = host.World.Grid.Revision; compoundRoomRevision = host.World.Rooms.Revision;
                    QueueCell(new CellCoord(3, 0), false); phase = 39; nextFrame = Time.frameCount + 2;
                }
                else if (phase == 39)
                { QueueCell(new CellCoord(3, 0), true); phase = 40; nextFrame = Time.frameCount + 2; }
                else if (phase == 40)
                {
                    QueueCell(new CellCoord(3, 0), false);
                    Assert.That(host.GetComponent<GridSandboxTools>().PendingBoundaryCount, Is.EqualTo(1));
                    Assert.That(host.World.Grid.GetBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
                    SelectTool("wall"); QueueCell(new CellCoord(3, 1), false); phase = 41; nextFrame = Time.frameCount + 2;
                }
                else if (phase == 41)
                { QueueCell(new CellCoord(3, 1), true); phase = 42; nextFrame = Time.frameCount + 2; }
                else if (phase == 42)
                {
                    QueueCell(new CellCoord(3, 1), false);
                    Assert.That(host.GetComponent<GridSandboxTools>().PendingBoundaryCount, Is.EqualTo(2));
                    Assert.That(host.World.Grid.Revision, Is.EqualTo(compoundGridRevision));
                    SelectTool("batch-apply", false);
                    Assert.That(host.GetComponent<GridSandboxTools>().LastFailure, Is.EqualTo(GridFailure.None));
                    Assert.That(host.World.Grid.Revision, Is.EqualTo(compoundGridRevision + 1));
                    Assert.That(host.World.Rooms.Revision, Is.EqualTo(compoundRoomRevision + 1));
                    Assert.That(host.World.Grid.GetBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.OpenDoor));
                    Assert.That(host.World.Grid.GetBoundary(new BoundaryCoord(3, 1, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.Open));
                    SelectTool("speed4", false); compoundStarted = Time.unscaledTime; phase = 43; nextFrame = Time.frameCount + 2;
                }
                else if (phase == 43)
                {
                    if (Time.unscaledTime - compoundStarted < .5f) return;
                    host.World.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, new CellCoord(3, 0), out float crossed);
                    Assert.That(crossed, Is.GreaterThan(0)); Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(8));
                    Assert.That(host.World.Environment.IsFaulted, Is.False); host.SetSimulationSpeed(0);
                    SelectTool("save", false); SelectTool("load", false);
                    Assert.That(host.GetComponent<GridSandboxTools>().LastPersistenceError, Is.Null);
                    Assert.That(host.World.Environment.TryGetChannel("gas.mist", out var definition), Is.True);
                    Assert.That(definition.Name, Is.EqualTo("Mist"));
                    phase = 44; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 44)
                {
                    SelectTool("debug-gas.mist"); CaptureUi(); phase = 45; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 45)
                {
                    overlayRefreshBefore = host.GetComponent<GridGasOverlay>().RefreshCount;
                    Assert.That(host.World.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(0, 0), 1, out _, out _), Is.True);
                    phase = 46; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 46)
                {
                    Assert.That(host.GetComponent<GridGasOverlay>().RefreshCount, Is.EqualTo(overlayRefreshBefore), "Temperature-only change must not rescan the mist overlay.");
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                    host.ReplaceWorld(GridGasHalfLifeTests.CreateWorld(1), host.Coordinates);
                    host.GetComponent<GridGasOverlay>().ShowChannel(GridGasHalfLifeTests.Channel);
                    Assert.That(host.World.Environment.TryAddDebugValue(GridGasHalfLifeTests.Channel, new CellCoord(0, 0), 80, out _, out _), Is.True);
                    host.SetSimulationSpeed(4); compoundStarted = Time.time;
                    nextFrame = Time.frameCount + 1; phase = 48;
                }
                else if (phase == 48)
                {
                    Assert.That(host.World.Environment.Query.TryGetValue(GridGasHalfLifeTests.Channel, new CellCoord(0, 0), out float gas), Is.True);
                    if (gas > 40 && Time.time - compoundStarted < 5) return;
                    Assert.That(gas, Is.GreaterThan(0).And.LessThanOrEqualTo(40), "Actual world Update must naturally reduce unventilated gas.");
                    host.SetSimulationSpeed(0);
                    File.WriteAllText(EvidencePath("gas-half-life-play.txt"), "PASS: actual GridWorldBehaviour Update at 4x reduced enclosed, unventilated gas from 80 to <=40 using a one-game-second half-life.\n");
                    // Use the same real mover and one available step for both passes.
                    host.ReplaceWorld(GridGasHalfLifeTests.CreateWorld(0, width: 2), host.Coordinates);
                    var mover = host.GetComponent<GridNavigationView>();
                    var cautious = new TraversalPolicy(environmentCosts: new[] {
                        new TraversalCostBand(GridGasHalfLifeTests.Channel, 0, 0, 10)
                    });
                    Assert.That(mover.PlaceMover(new CellCoord(0, 0), cautious), Is.True);
                    Assert.That(mover.MoveTo(new CellCoord(1, 0)).Cost, Is.EqualTo(100));
                    host.SetSimulationSpeed(1);
                    walkStarted = Time.unscaledTimeAsDouble;
                    nextFrame = Time.frameCount + 1; phase = 49;
                }
                else if (phase == 49 || phase == 50)
                {
                    var mover = host.GetComponent<GridNavigationView>();
                    if (mover.IsMoving) return;
                    double elapsed = Time.unscaledTimeAsDouble - walkStarted;
                    // Arrival is observed on a frame boundary.
                    Assert.That(elapsed, Is.EqualTo(1).Within(Time.unscaledDeltaTime + .05));
                    var goal = new CellCoord(1, 0);
                    Assert.That(mover.CurrentCell, Is.EqualTo(goal));
                    if (phase == 49)
                    {
                        cleanWalkSeconds = elapsed;
                        Assert.That(host.World.Environment.TryAddDebugValue(GridGasHalfLifeTests.Channel, goal, 80, out _, out _), Is.True);
                        Assert.That(mover.PlaceMover(new CellCoord(0, 0)), Is.True);
                        Assert.That(mover.MoveTo(goal).Cost, Is.EqualTo(900));
                        walkStarted = Time.unscaledTimeAsDouble;
                        phase = 50; nextFrame = Time.frameCount + 1;
                        return;
                    }
                    File.WriteAllText(EvidencePath("mover-duration.txt"),
                        FormattableString.Invariant($"PASS: same mover and ground step at 1x; clean score=100 elapsed={cleanWalkSeconds:F4}s; gas score=900 elapsed={elapsed:F4}s.\n"));
                    host.SetSimulationSpeed(0);
                    // The final map is two cells wide. Use the actual toolbar and input path on a visible cell.
                    host.SetProducerOutputs("test-kiln", new[] { new EnvironmentSource(goal, EnvironmentChannels.Smoke, 17) });
                    SelectTool("smoke"); QueueCell(goal, false);
                    nextFrame = Time.frameCount + 3; phase = 51;
                }
                else if (phase == 51)
                {
                    QueueCell(new CellCoord(1, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 52;
                }
                else if (phase == 52)
                {
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(2));
                    SelectTool("clear-source"); QueueCell(new CellCoord(1, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 53;
                }
                else if (phase == 53)
                {
                    QueueCell(new CellCoord(1, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 54;
                }
                else if (phase == 54)
                {
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(1));
                    Assert.That(host.EnvironmentInputs.GetSource(0).ProducerId, Is.EqualTo("test-kiln"));
                    File.WriteAllText(EvidencePath("producers-modules.txt"), "PASS: co-located producers, independent removal, actual manual tool clear, extra module state and mover policy via Save/Load.\n");
                    var meshWorld = new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                    host.ReplaceWorld(meshWorld, host.Coordinates);
                    host.GetComponent<GridGasOverlay>().ShowChannel(EnvironmentChannels.Smoke);
                    host.GetComponent<GridView>().enabled = true;
                    GridEnvironmentTests.Edge(meshWorld, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
                    GridEnvironmentTests.Edge(meshWorld, 2, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
                    phase = 56; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 56)
                {
                    GridEnvironmentTests.Edge(host.World, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
                    phase = 57; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 57)
                {
                    var mesh = host.GetComponentsInChildren<MeshFilter>().Single(f => f.sharedMesh.name == "World Grid Boundaries").sharedMesh;
                    var indices = mesh.GetTriangles(0);
                    var vertices = mesh.vertices;
                    int walls = 0;
                    for (int i = 0; i < indices.Length; i += 6)
                    {
                        var a = vertices[indices[i]]; var b = vertices[indices[i + 1]];
                        if (Math.Abs(a.x - b.x) > Math.Abs(a.y - b.y)) continue;
                        float expected = host.transform.InverseTransformPoint(host.Coordinates.GetCellOriginWorld(new CellCoord(2, 0))).x;
                        Assert.That((a.x + b.x) * .5f, Is.EqualTo(expected).Within(.001f));
                        walls++;
                    }
                    Assert.That(walls, Is.EqualTo(1), "The surviving wall occupies the removed wall's mesh slot.");
                    FacilityVerification.Verify();
                    ConstructionVerification.Verify();
                    DungeonStory.Tests.WorldContracts.WorldContentContractTests.VerifyBeltCargo();
                    DungeonStory.Tests.WorldContracts.WorldContentContractTests.OlderWorldGainsNewFacilityGasWithoutLosingExistingConcentrations();
                    DungeonStory.Tests.WorldContracts.WorldPublicContractTests.VerifyInPlay(host);
                    DungeonStory.Tests.WorldContracts.RuntimeAuditTests.Verify();
                    DungeonStory.Tests.WorldContracts.SpatialAuditTests.Verify();
                    DungeonStory.Tests.WorldContracts.OperationsAuditTests.Verify();
                    DungeonStory.Tests.WorldContracts.StagedConstructionTests.Verify();
                    File.WriteAllText(EvidencePath("construction-reservations.txt"),
                        "PASS: warehouse pickup cancellation released all six units, the replacement site consumed four, and staged consumption and recovery survived reload.\n");
                    DungeonStory.Tests.WorldContracts.PresentationAuditTests.Verify(host);
                    File.WriteAllText(EvidencePath("world-audit-contracts.txt"),
                        "PASS: runtime, spatial/environment/navigation, operations, and presentation public contracts.\n");
                    File.WriteAllText(EvidencePath("world-public-contracts.txt"), "PASS: independent public API assembly, actual construction and shared stock, committed event order, atomic environment input, immutable definitions, save rejection and belt timing.\n");
                    GroundHaulingTests.MixedGroundCargoSharesOneTripAndInaccessiblePileStaysBehindWall();
                    GroundHaulingTests.ReservedPickupSurvivesRestoreAndLoadReachesAnotherStore(false);
                    GroundHaulingTests.ReservedPickupSurvivesRestoreAndLoadReachesAnotherStore(true);
                    GroundHaulingTests.DesignatedRockIsWorkedIntoLooseStoneAndPhysicallyStored();
                    GridEnvironmentTests.Edge(host.World, 2, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
                    SelectTool("facility-panel");
                    nextFrame = Time.frameCount + 3; phase = 58;
                }
                else if (phase == 58)
                {
                    SelectTool("facility-supply", false);
                    QueueCell(new CellCoord(0, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 59;
                }
                else if (phase == 59)
                {
                    QueueCell(new CellCoord(0, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 60;
                }
                else if (phase == 60)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    root.Q<TextField>("facility-item").value = "wood";
                    root.Q<IntegerField>("facility-units").value = 12;
                    SelectTool("facility-add", false);
                    Assert.That(host.World.Construction.Supplies.Single().Inventory.Count("wood"), Is.EqualTo(12));
                    SelectTool("facility-worker", false);
                    QueueCell(new CellCoord(2, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 61;
                }
                else if (phase == 61)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 62;
                }
                else if (phase == 62)
                {
                    Assert.That(host.World.Construction.Workforce.Workers.Count, Is.EqualTo(1));
                    host.GetComponent<UIDocument>().rootVisualElement.Q<DropdownField>("facility-definition").value = "table";
                    SelectTool("facility-place");
                    QueueCell(new CellCoord(2, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 63;
                }
                else if (phase == 63)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 64;
                }
                else if (phase == 64)
                {
                    Assert.That(host.World.Construction.Sites.Single().Cell, Is.EqualTo(new CellCoord(2, 0)));
                    Assert.That(host.World.Facilities.Nodes, Is.Empty);
                    host.World.Tick(.1, host.EnvironmentInputs);
                    Assert.That(host.World.Construction.Supplies.Single().Inventory.Available("wood"), Is.EqualTo(8));
                    SelectTool("facility-inspect");
                    QueueCell(new CellCoord(0, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 68;
                }
                else if (phase == 68)
                {
                    QueueCell(new CellCoord(0, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 69;
                }
                else if (phase == 69)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<Label>("facility-details").text, Does.Contain("Stockpile"));
                    root.Q<IntegerField>("facility-units").value = 9;
                    SelectTool("facility-take", false);
                    var stock = host.World.Construction.Supplies.Single().Inventory;
                    Assert.That(stock.Count("wood"), Is.EqualTo(12), "The toolbar must reject a withdrawal that includes reserved timber.");
                    Assert.That(stock.Available("wood"), Is.EqualTo(8));
                    host.SetSimulationSpeed(4);
                    nextFrame = Time.frameCount + 1; phase = 65;
                }
                else if (phase == 65)
                {
                    if (host.World.Facilities.Nodes.Count == 0) return;
                    Assert.That(host.World.Construction.Sites, Is.Empty);
                    Assert.That(host.World.Construction.Supplies.Single().Inventory.Count("wood"), Is.EqualTo(8));
                    host.SetSimulationSpeed(0);
                    SelectTool("facility-inspect");
                    QueueCell(new CellCoord(2, 0), false);
                    nextFrame = Time.frameCount + 3; phase = 66;
                }
                else if (phase == 66)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 67;
                }
                else if (phase == 67)
                {
                    var table = host.World.Facilities.Nodes.Single();
                    Assert.That(table.Definition.Id, Is.EqualTo("table"));
                    Assert.That(table.Cell, Is.EqualTo(new CellCoord(2, 0)));
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    root.Q<TextField>("facility-item").value = "meal";
                    root.Q<IntegerField>("facility-units").value = 1;
                    root.Q<TextField>("facility-actor").value = "ui-diner";
                    SelectTool("facility-add", false); SelectTool("facility-reserve", false);
                    Assert.That(table.Inventory.Count("meal"), Is.EqualTo(1));
                    Assert.That(table.OccupiedSeats, Is.EqualTo(1));
                    SelectTool("facility-eat", false); SelectTool("facility-release", false);
                    Assert.That(table.Inventory.Total, Is.Zero); Assert.That(table.OccupiedSeats, Is.Zero);
                    SelectTool("facility-remove", false);
                    Assert.That(host.World.Facilities.Nodes, Is.Empty);
                    File.WriteAllText(EvidencePath("construction-play.txt"), "PASS: pending toolbar order, physical delivery and build, shortages and concurrent workers, blocked route and repair, pause and cancel with cargo, legacy worlds and carrying save resume.\n");
                    var ejectorCell = new CellCoord(1, 0);
                    var receiverCell = new CellCoord(2, 0);
                    var facilities = host.World.Facilities;
                    Assert.That(facilities.TryPlaceForSetup("ui-ejector", "ejector", ejectorCell, 0, out var error), Is.True, error);
                    Assert.That(facilities.TryPlaceForSetup("ui-processor", "processor", receiverCell, 0, out error), Is.True, error);
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(ejectorCell)), Is.True);
                    SelectTool("facility-inspect");
                    root.Q<IntegerField>("facility-target").value = 2;
                    root.Q<FloatField>("facility-rate").value = 1;
                    SelectTool("facility-demand", false);
                    QueueCell(receiverCell, false);
                    nextFrame = Time.frameCount + 3; phase = 70;
                }
                else if (phase == 70)
                {
                    QueueCell(new CellCoord(2, 0), true);
                    nextFrame = Time.frameCount + 3; phase = 71;
                }
                else if (phase == 71)
                {
                    var facilities = host.World.Facilities;
                    Assert.That(facilities.TryGetSnapshot("ui-ejector", out var sender), Is.True);
                    Assert.That(sender.DestinationId, Is.EqualTo("ui-processor"));
                    Assert.That(facilities.RequestedStock("ui-processor", "meal"), Is.EqualTo(2));
                    File.WriteAllText(EvidencePath("facility-play.txt"), "PASS: toolbar supply, worker, pending site, stock delivery, construction, operating table, seat, dining and removal; power, fluid, belts, production, interrupted hauling, save restoration and processor demand selection.\n");
                    var catalog = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>(
                        "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
                    host.ReplaceWorld(catalog.CreateWorld(12, 3, new CellData(TerrainKind.Ground, CellArea.Interior)), host.Coordinates);
                    // Render the actual controls at a readable size for the visual report.
                    capturedPanel.targetTexture = null;
                    uiTarget.Release(); Object.DestroyImmediate(uiTarget);
                    uiTarget = new RenderTexture(1920, 1080, 24);
                    uiTarget.Create(); capturedPanel.targetTexture = uiTarget;
                    var shelves = host.World.Facilities;
                    Assert.That(shelves.TryPlaceForSetup("wood-rack", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
                    Assert.That(shelves.TryPlaceForSetup("meal-rack", "shop-shelf", new CellCoord(8, 0), 0, out reason), Is.True, reason);
                    nextFrame = Time.frameCount + 4; phase = 72;
                }
                else if (phase >= 72 && phase <= 76)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    if (phase == 74 || phase == 76)
                        CaptureUi(phase == 74 ? "shelf-wood.png" : "shelf-meal.png", root.Q("shelf-settings"));
                    if (phase == 72 || phase == 74)
                    {
                        var cell = new CellCoord(phase == 72 ? 3 : 8, 0);
                        Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(cell)), Is.True);
                        SelectTool("facility-inspect");
                        phase++; nextFrame = Time.frameCount + 4; return;
                    }
                    if (phase == 73 || phase == 75)
                    {
                        bool wood = phase == 73;
                        root.Q<DropdownField>("shelf-item").value = wood ? "wood" : "meal";
                        root.Q<IntegerField>("shelf-target").value = wood ? 1 : 2;
                        SelectTool("shelf-apply", false);
                        Assert.That(root.Q<Label>("shelf-current").text, Is.EqualTo(wood ? "Selling wood · Target 1" : "Selling meal · Target 2"));
                        phase++; nextFrame = Time.frameCount + 4; return;
                    }
                    var definition = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
                    host.ReplaceWorld(definition.CreateWorld(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    var dining = host.World;
                    Assert.That(dining.Facilities.TryPlaceForSetup("kitchen", "restaurant-kitchen", new CellCoord(2, 0), 0, out var reason), Is.True, reason);
                    Assert.That(dining.Facilities.TryPlaceForSetup("table", "table", new CellCoord(8, 0), 0, out reason), Is.True, reason);
                    Assert.That(dining.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                    Assert.That(dining.Facilities.TryDepositItem("kitchen", "drinking-water", 1), Is.True);
                    Assert.That(dining.Construction.Workforce.TryAdd("scene-cook", new CellCoord(1, 0), 4), Is.True);
                    Assert.That(dining.Residents.TryEnroll("scene-cook"), Is.True);
                    InspectKitchen();
                    var camera = host.WorldCamera;
                    var center = host.Coordinates.GetCellCenterWorld(new CellCoord(5, 0));
                    camera.transform.position = new Vector3(center.x, center.y, camera.transform.position.z);
                    camera.orthographicSize = 2.2f;
                    phase = 77; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 77)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    root.Q<DropdownField>("dining-menu").value = "stew";
                    root.Q<IntegerField>("dining-price").value = 7;
                    SelectTool("facility-dining-list", false);
                    Assert.That(host.World.Shops.MenuPrice("kitchen", "stew"), Is.EqualTo(7));
                    SelectTool("facility-dining-unlist", false);
                    Assert.That(host.World.Shops.MenuPrice("kitchen", "stew"), Is.Zero);
                    root.Q<IntegerField>("dining-price").value = 6;
                    SelectTool("facility-dining-list", false);
                    root.Q<DropdownField>("dining-cook").value = "scene-cook";
                    SelectTool("facility-dining-cook", false);
                    Assert.That(host.World.Shops.TryReadCook("kitchen", out var cook), Is.True);
                    Assert.That(cook, Is.EqualTo("scene-cook"));
                    root.Q<IntegerField>("dining-wallet").value = 10;
                    SelectTool("facility-dining-admit", false);
                    QueueCell(new CellCoord(5, 0), false);
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 78)
                {
                    CaptureUi("restaurant-menu.png", host.GetComponent<UIDocument>().rootVisualElement.Q("dining-settings"));
                    QueueCell(new CellCoord(5, 0), true);
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 79)
                {
                    Assert.That(host.World.Shops.Customers.Single().MenuId, Is.EqualTo("stew"), "The entrance click must admit the selected order.");
                    QueueCell(new CellCoord(5, 0), false);
                    host.WorldCamera.targetTexture = null;
                    renderTarget.Release(); Object.DestroyImmediate(renderTarget);
                    renderTarget = new RenderTexture(1440, 600, 24);
                    renderTarget.Create();
                    host.WorldCamera.targetTexture = renderTarget;
                    AdvanceDiningTo(ShopPhase.AwaitingMeal, false);
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase >= 80 && phase <= 82)
                {
                    string step = phase == 80 ? "waiting" : phase == 81 ? "serving" : "eating";
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    CaptureUi("restaurant-" + step + "-status.png", root.Q("dining-settings"));
                    CaptureDiningRoom("restaurant-" + step + ".png");
                    if (phase < 82)
                    {
                        AdvanceDiningTo(phase == 80 ? ShopPhase.AwaitingMeal : ShopPhase.Eating, true);
                        phase++; nextFrame = Time.frameCount + 4; return;
                    }
                    for (int i = 0; i < 800 && host.World.Shops.Customers.Count > 0; i++) host.World.Tick(.1, host.EnvironmentInputs);
                    Assert.That(host.World.Shops.TotalExited, Is.EqualTo(1));
                    Assert.That(host.World.Shops.Revenue, Is.EqualTo(6));
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.EatingScene(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    var camera = host.WorldCamera;
                    var tableCenter = host.Coordinates.GetCellCenterWorld(new CellCoord(8, 0));
                    camera.transform.position = new Vector3(tableCenter.x, tableCenter.y, camera.transform.position.z);
                    camera.orthographicSize = 1.15f;
                    phase = 83; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 83)
                {
                    const string id = DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.Diner;
                    Assert.That(host.World.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
                    var details = host.GetComponent<UIDocument>().rootVisualElement.Q<Label>("facility-details");
                    foreach (var cell in new[] { worker.Cell, new CellCoord(8, 0) })
                    {
                        Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(cell)), Is.True);
                        SelectTool("facility-inspect");
                        int candidates = host.World.Grid.GetPlacements(cell).Count + host.World.Construction.Workforce.WorkerSnapshots.Count;
                        for (int i = 1; i < candidates && !details.text.StartsWith(id, StringComparison.Ordinal); i++)
                            SelectTool("facility-next", false);
                        if (details.text.StartsWith(id, StringComparison.Ordinal)) break;
                    }
                    Assert.That(details.text, Does.StartWith(id).And.Contain("Eating at restaurant"));
                    Assert.That(host.GetComponent<UIDocument>().rootVisualElement.Q("resident-work-priorities"), Is.Null);
                    phase = 84; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 84)
                {
                    const string id = DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.Diner;
                    Assert.That(host.World.Residents.TryRead(id, out var diner), Is.True);
                    Assert.That(diner.RestaurantMeal && diner.Action == "Eating at restaurant", Is.True);
                    CaptureDiningRoom("restaurant-resident-eating.png");
                    CaptureUi("restaurant-resident-eating-status.png", host.GetComponent<UIDocument>().rootVisualElement.Q("facility-details"));
                    workBoardChecks = VerifyWorkBoard();
                    workBoardRefreshAt = Time.unscaledTime;
                    phase = 840;
                }
                else if (phase == 840)
                {
                    if (Time.unscaledTime < workBoardRefreshAt) return;
                    if (workBoardChecks.MoveNext())
                        workBoardRefreshAt = Time.unscaledTime + .25f;
                    else
                    {
                        workBoardChecks = null;
                        BeginBuffetPlanChecks();
                    }
                }
                else if (phase == 841) AdvanceBuffetPlanChecks();
                else if (phase == 842) AdvanceProductionOrderChecks();
                else if (phase == 845) AdvanceHouseholdNightCapture();
                else if (phase == 846) AdvanceFamilyPlanningCapture();
                else if (phase == 847) AdvanceAffairCapture();
                else if (phase == 848) AdvanceChildbirthCapture();
                else if (phase == 849) AdvanceChildcareCapture();
                else if (phase == 850) AdvanceFamilyPlayCapture();
                else if (phase == 1770) AdvanceCultivationCapture();
                else if (phase == 1790) AdvanceFireCapture();
                else if (phase == 851) AdvanceResearchCapture();
                else if (phase == 853) AdvanceExpeditionCapture();
                else if (phase == 854)
                {
                    if (guardLifeCapture.MoveNext()) nextFrame = Time.frameCount + 2;
                    else Finish(true, "GUARD_LIFE=PASS resident and visitor needs, patrol, ration consumption, return to duty, combat injury, capture, return in custody and JSON reload.");
                }
                else if (phase == 852) AdvanceCaravanCapture();
                else if (phase == 843)
                {
                    if (conversationEmoteChecks.MoveNext()) nextFrame = Time.frameCount + 4;
                    else Finish(true, "CONVERSATION_EMOTE=PASS one rendered emote over the talking residents, hidden before and after one rumor transfer.");
                }
                else if (phase == 85 || phase == 87)
                {
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(8, 0))), Is.True);
                    SelectTool("facility-inspect");
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 86)
                {
                    CaptureDiningRoom("buffet-counter-stock.png");
                    CaptureUi("buffet-counter-stock-status.png", host.GetComponent<UIDocument>().rootVisualElement.Q("facility-details"));
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.ResidentRestaurantTests.ServeBuffetScene(host.World), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    phase = 87; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 88)
                {
                    Assert.That(host.World.Shops.Customers.Single().Phase, Is.EqualTo(ShopPhase.Eating));
                    CaptureDiningRoom("buffet-counter-eating.png");
                    CaptureUi("buffet-counter-eating-status.png", host.GetComponent<UIDocument>().rootVisualElement.Q("dining-settings"));
                    Assert.That(host.World.Construction.Workforce.TryAdd("mira", new CellCoord(2, 0), 4), Is.True);
                    Assert.That(host.World.Residents.TryEnroll("mira"), Is.True);
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(2, 0))), Is.True);
                    SelectTool("facility-inspect");
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<Label>("facility-details").text, Does.StartWith("mira"));
                    root.Q<Foldout>("resident-traits").value = true;
                    phase = 89; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 89)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    var choice = root.Q<DropdownField>("resident-trait-choice");
                    var expected = host.World.Residents.GetTraits("mira").Select(trait => trait.Id).ToList();
                    choice.value = "trait:small-appetite";
                    SelectTool("facility-trait-gain", false);
                    expected.Add("trait:small-appetite");
                    Assert.That(host.World.Residents.GetTraits("mira").Select(trait => trait.Id), Is.EquivalentTo(expected));
                    choice.value = "trait:light-sleeper";
                    SelectTool("facility-trait-gain", false);
                    expected.Add("trait:light-sleeper");
                    Assert.That(host.World.Residents.GetTraits("mira").Select(trait => trait.Id), Is.EquivalentTo(expected));
                    phase = 90; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 90)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    var traits = host.World.Residents.GetTraits("mira");
                    foreach (var trait in traits)
                        Assert.That(root.Q<Label>("resident-trait-list").text, Does.Contain(trait.Label).And.Contain(trait.Description));
                    CaptureUi("resident-traits.png", root.Q("resident-traits"), root.Q("facility-details"));
                    var remaining = traits.Where(trait => trait.Id != "trait:small-appetite").Select(trait => trait.Id).ToArray();
                    root.Q<DropdownField>("resident-trait-choice").value = "trait:small-appetite";
                    SelectTool("facility-trait-lose", false);
                    Assert.That(host.World.Residents.GetTraits("mira").Select(trait => trait.Id), Is.EquivalentTo(remaining));
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.ReturningPatronWithOffer(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    phase = 91; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 91)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    admissionsActor = host.World.Shops.Customers.Single().CharacterId;
                    Assert.That(host.World.Patrons.TryRead(admissionsActor, out var patron) && patron.HasOffer && patron.Visits >= 2, Is.True);
                    var entry = new CellCoord(0, 0);
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(entry)), Is.True);
                    root.Q<IntegerField>("facility-units").value = 10;
                    SelectTool("facility-patron-open", false);
                    Assert.That(host.World.PatronEntrance, Is.EqualTo(entry));
                    root.Q<DropdownField>("external-character-choice").value = admissionsActor;
                    SelectTool("facility-inspect-external", false);
                    Assert.That(root.Q<Label>("membership-state").text, Does.Not.Contain(patron.OriginId));
                    phase = 97; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 97)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.Patrons.TryRead(admissionsActor, out var patron), Is.True);
                    CaptureUi("shop-automatic-entrance.png", root.Q("shop-status"));
                    SelectTool("facility-patron-close", false);
                    Assert.That(host.World.PatronEntrance, Is.Null);
                    CaptureUi("visitor-recruitment.png", root.Q("dungeon-membership"));
                    FocusOnMember(host.World.Shops.Customers.Single().Cell);
                    CaptureVisitingCharacter("visitor-character.png", host.World.Shops.Customers.Single().Cell);
                    Assert.That(host.World.TryRecruitCharacter(admissionsActor, out var recruitmentFailure), Is.True, recruitmentFailure);
                    Assert.That(host.World.TryReadKinOrigin(admissionsActor, out string origin, out _), Is.True);
                    Assert.That(origin, Is.EqualTo(patron.OriginId));
                    Assert.That(host.World.Residents.TryRead(admissionsActor, out _), Is.True);
                    root.Q<Foldout>("resident-journal").value = true;
                    phase = 92; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 92)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.Residents.GetRecentActivity(admissionsActor).Count(entry => entry.KindId == "journal:recruited"), Is.EqualTo(1));
                    var bodyStatus = root.Q<Label>("body-status");
                    foreach (var capacity in new[] { "auditory-sensing", "communication", "immune-defense", "arcane-conduction" })
                        Assert.That(bodyStatus.text, Does.Contain("capacity:" + capacity));
                    CaptureUi("resident-body-capacities.png", bodyStatus);
                    CaptureUi("visitor-recruited.png", root.Q("resident-journal"), root.Q("dungeon-membership"));
                    host.ReplaceWorld(CreateHealthWard(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    phase = 920; nextFrame = Time.frameCount + 5;
                }
                else if (phase == 920)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(3, 0))), Is.True);
                    SelectTool("facility-inspect");
                    root.Q<Toggle>("medical-expanded").value = true;
                    SelectTool("facility-inspect");
                    root.Q<DropdownField>("body-part").value = "hand:left";
                    root.Q<DropdownField>("medical-procedure").value = "surgery:fit-work-hand";
                    SelectTool("facility-inspect");
                    phase = 921; nextFrame = Time.frameCount + 5;
                }
                else if (phase == 921)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    SelectTool("facility-inspect");
                    Assert.That(root.Q<DropdownField>("medical-supply").choices, Does.Contain("ward-stock"));
                    root.Q<DropdownField>("medical-clinician").value = "ward-doctor";
                    root.Q<DropdownField>("medical-supply").value = "ward-stock";
                    SelectTool("facility-medical-start", false);
                    Assert.That(host.World.Medicine.TryRead("ward-patient", out _), Is.True);
                    host.World.Tick(1, host.EnvironmentInputs);
                    SelectTool("facility-inspect");
                    phase = 922; nextFrame = Time.frameCount + 5;
                }
                else if (phase == 922)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    CaptureUi("health-operation.png", root.Q("medical-panel"));
                    host.World.Tick(30, host.EnvironmentInputs);
                    Assert.That(host.World.Bodies.TryReadPart("ward-patient","hand:left",out var hand) &&
                        !string.IsNullOrEmpty(hand.ImplantId), Is.True, "The fitted prosthesis must be visible on the patient's body.");
                    SelectTool("facility-inspect");
                    phase = 923; nextFrame = Time.frameCount + 5;
                }
                else if (phase == 923)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<Label>("health-course").text, Does.Contain("장착"));
                    CaptureUi("health-prosthesis.png", root.Q("medical-panel"));
                    root.Q<Toggle>("medical-expanded").value = false;
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.WoundedRaiderOutsidePrison(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    var guard = host.World.Construction.Workforce.WorkerSnapshots.Single();
                    escortResident = guard.Id;
                    guardStart = guard.Cell;
                    Assert.That(host.World.Construction.Workforce.SetPaused(escortResident, false), Is.True);
                    phase = 93; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 93)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    var raider = host.World.Defense.ReadInvader(0);
                    admissionsActor = raider.CharacterId;
                    var choice = root.Q<DropdownField>("external-character-choice");
                    SelectTool("facility-inspect");
                    Assert.That(choice.choices, Does.Contain(admissionsActor));
                    choice.value = admissionsActor;
                    SelectTool("facility-inspect-external", false);
                    root.Q<Foldout>("resident-journal").value = true;
                    root.Q<Foldout>("resident-traits").value = true;
                    root.Q<DropdownField>("resident-trait-choice").value = DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.Quartermaster;
                    phase = 102; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 102)
                {
                    var raider = host.World.Defense.ReadInvader(0);
                    SelectTool("facility-trait-gain", false);
                    var cell = new CellCoord(Mathf.RoundToInt(raider.X), Mathf.RoundToInt(raider.Y));
                    FocusOnMember(cell);
                    capturedEquipment = host.World.GetEquippedItems(admissionsActor).ToArray();
                    Assert.That(capturedEquipment, Is.Not.Empty);
                    phase = 98; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 98)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.TryReadActorCell(admissionsActor, out var cell), Is.True);
                    CaptureVisitingCharacter("invader-character.png", cell);
                    Assert.That(root.Q<Label>("membership-state").text, Does.Contain(capturedEquipment[0]));
                    var prison = root.Q<DropdownField>("capture-prison");
                    Assert.That(prison.choices, Does.Contain("prison"));
                    prison.value = "prison";
                    SelectTool("facility-capture", false);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive) && captive.InTransit, Is.True);
                    Assert.That(host.World.Facilities.TryGetSnapshot(captive.PrisonId, out var destination), Is.True);
                    escortStart = captive.Cell; escortGoal = destination.Cell;
                    phase = 103; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 103)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    var choice = root.Q<DropdownField>("capture-prison");
                    Assert.That(choice.choices, Does.Contain("annex"));
                    choice.value = "annex";
                    CaptureUi("escort-redirect.png", root.Q("dungeon-membership"));
                    SelectTool("facility-redirect-prisoner", false);
                    Assert.That(host.World.Captivity.Occupied("prison"), Is.Zero);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    Assert.That(captive.PrisonId, Is.EqualTo("annex"));
                    Assert.That(host.World.Facilities.TryGetSnapshot("annex", out var destination), Is.True);
                    escortGoal = destination.Cell;
                    phase = 99; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 99)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive) && captive.InTransit, Is.True);
                    Assert.That(root.Q<Button>("facility-persuade").enabledSelf, Is.False);
                    var choice = root.Q<DropdownField>("escort-resident");
                    Assert.That(choice.choices, Does.Contain(escortResident));
                    choice.value = escortResident;
                    SelectTool("facility-assign-escort", false);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out captive), Is.True);
                    Assert.That(captive.EscortResidentId, Is.EqualTo(escortResident));
                    phase = 105; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 105)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    CaptureUi("escort-orders.png", root.Q("dungeon-membership"));
                    SelectTool("facility-release-escort", false);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    Assert.That(captive.AwaitingManualEscort, Is.True);
                    Assert.That(captive.EscortResidentId, Is.Null);
                    phase = 106; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 106)
                {
                    SelectTool("facility-auto-escort", false);
                    host.World.Tick(.1, host.EnvironmentInputs);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    Assert.That(captive.EscortResidentId, Is.EqualTo(escortResident));
                    Assert.That(captive.Cell, Is.EqualTo(escortStart));
                    BeginEscortFrames("escort");
                    phase = 100; nextFrame = Time.frameCount + 3;
                }
                else if (phase == 100)
                {
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    Assert.That(host.World.TryReadActorCell(escortResident, out var guard), Is.True);
                    if (captive.EscortTogether) Assert.That(captive.IsCarried, Is.EqualTo(escortFramePrefix == "carry"));
                    string stage = captive.IsCarried ? "carried" : captive.EscortTogether ? "together" : "approach";
                    WriteEscortFrame(stage, guard, captive.Cell);
                    if (escortFrame == 1) File.Copy(EvidencePath($"{escortFramePrefix}-000.png"), EvidencePath($"{escortFramePrefix}-departure.png"), true);
                    if (captive.EscortTogether && captive.Cell.X == (escortStart.X + escortGoal.X) / 2)
                        File.Copy(EvidencePath($"{escortFramePrefix}-{escortFrame - 1:D3}.png"), EvidencePath($"{escortFramePrefix}-midway.png"), true);
                    var prior = captive;
                    CellCoord current = guard;
                    for (int i = 0; i < 100 && captive.InTransit && captive.Cell == prior.Cell &&
                        current == guard && captive.EscortTogether == prior.EscortTogether; i++)
                    {
                        host.World.Tick(.1, host.EnvironmentInputs);
                        Assert.That(host.World.Captivity.TryRead(admissionsActor, out captive), Is.True);
                        Assert.That(host.World.TryReadActorCell(escortResident, out current), Is.True);
                    }
                    Assert.That(!captive.InTransit || captive.Cell != prior.Cell || current != guard ||
                        captive.EscortTogether != prior.EscortTogether, Is.True, "Neither actor reached the next escort step.");
                    if (captive.InTransit && !captive.EscortTogether) Assert.That(captive.Cell, Is.EqualTo(escortStart));
                    if (captive.EscortTogether) Assert.That(current, Is.EqualTo(captive.Cell));
                    phase = captive.InTransit ? 100 : 101;
                    nextFrame = Time.frameCount + 2;
                }
                else if (phase == 101)
                {
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var arrived), Is.True);
                    Assert.That(arrived.Cell, Is.EqualTo(escortGoal));
                    Assert.That(arrived.EscortResidentId, Is.Null);
                    Assert.That(host.World.TryReadActorCell(escortResident, out var guard), Is.True);
                    Assert.That(guard, Is.EqualTo(escortGoal));
                    Assert.That(host.World.Residents.GetRecentActivity(escortResident).Count(e => e.Description.Contains("감옥에 인계했다")), Is.EqualTo(1));
                    WriteEscortFrame("handoff", guard, arrived.Cell);
                    File.Copy(EvidencePath($"{escortFramePrefix}-{escortFrame - 1:D3}.png"), EvidencePath($"{escortFramePrefix}-arrival.png"), true);
                    if (escortFramePrefix == "carry")
                    {
                        Assert.That(arrived.IsDowned && !arrived.IsCarried, Is.True);
                        FinishEscortCapture();
                        return;
                    }
                    SelectTool("facility-inspect-external", false);
                    FocusOnMember(escortGoal);
                    phase = 94; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 94)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    CaptureVisitingCharacter("prisoner-character.png", captive.Cell);
                    CaptureUi("prisoner-intake.png", root.Q("dungeon-membership"), root.Q("facility-details"));
                    SelectTool("facility-intimidate", false);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out captive) && captive.HasIntel, Is.True);
                    for (int i = 0; i < 12 && !captive.WillMutate; i++)
                    {
                        host.World.Tick(captive.InterviewWait + .05, host.EnvironmentInputs);
                        root.Q<DropdownField>("external-character-choice").value = admissionsActor;
                        SelectTool("facility-inspect-external", false);
                        SelectTool("facility-persuade", false);
                        Assert.That(host.World.Captivity.TryRead(admissionsActor, out captive), Is.True);
                    }
                    Assert.That(captive.WillMutate, Is.True);
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 95)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    CaptureUi("invader-recruitment.png", root.Q("dungeon-membership"));
                    SelectTool("facility-convert", false);
                    Assert.That(host.World.TryReadKinAppearance(admissionsActor, out _), Is.True);
                    Assert.That(host.World.Residents.TryRead(admissionsActor, out _), Is.True);
                    Assert.That(host.World.Residents.GetTraits(admissionsActor).Any(t => t.Id == DungeonStory.Tests.WorldContracts.CharacterRecruitmentTests.Quartermaster), Is.True);
                    phase++; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 96)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(host.World.TryReadActorCell(admissionsActor, out var cell), Is.True);
                    Assert.That(host.World.Residents.GetRecentActivity(admissionsActor).Count(entry => entry.KindId == "journal:recruited"), Is.EqualTo(1));
                    Assert.That(host.World.GetEquippedItems(admissionsActor), Is.EqualTo(capturedEquipment));
                    Assert.That(root.Q<Label>("membership-state").text, Does.Contain(capturedEquipment[0]));
                    CaptureVisitingCharacter("converted-character.png", cell);
                    CaptureUi("invader-recruited.png", root.Q("resident-journal"), root.Q("dungeon-membership"));
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.MonsterAppearanceTests.ConvertedMarshWarden(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    phase = 104; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 104)
                {
                    var member = host.World.Construction.Workforce.WorkerSnapshots.Single(w => host.World.TryReadKinAppearance(w.Id, out _));
                    FocusOnMember(member.Cell);
                    CaptureVisitingCharacter("marsh-warden.png", member.Cell);
                    host.ReplaceWorld(DungeonStory.Tests.WorldContracts.CaptivityContractTests.DownedRaiderOutsidePrison(), host.Coordinates);
                    host.SetSimulationSpeed(0);
                    var guard = host.World.Construction.Workforce.WorkerSnapshots.Single();
                    guardStart = guard.Cell;
                    escortResident = guard.Id;
                    Assert.That(host.World.Construction.Workforce.SetPaused(guard.Id, false), Is.True);
                    phase = 107; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 107)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    admissionsActor = host.World.Defense.ReadInvader(0).CharacterId;
                    SelectTool("facility-inspect");
                    root.Q<DropdownField>("external-character-choice").value = admissionsActor;
                    SelectTool("facility-inspect-external", false);
                    phase = 108; nextFrame = Time.frameCount + 4;
                }
                else if (phase == 108)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<Label>("membership-state").text, Does.Contain("운반 필요"));
                    root.Q<DropdownField>("capture-prison").value = "east-prison";
                    SelectTool("facility-capture", false);
                    Assert.That(host.World.Captivity.TryRead(admissionsActor, out var captive), Is.True);
                    Assert.That(captive.IsDowned && captive.IsConscious && !captive.IsCarried, Is.True);
                    escortStart = captive.Cell;
                    Assert.That(host.World.Facilities.TryGetSnapshot(captive.PrisonId, out var destination), Is.True);
                    escortGoal = destination.Cell;
                    host.World.Tick(.1, host.EnvironmentInputs);
                    BeginEscortFrames("carry");
                    phase = 100; nextFrame = Time.frameCount + 3;
                }
                else
                {
                    Assert.That(Object.FindObjectsByType<GridWorldBehaviour>(FindObjectsSortMode.None), Is.Empty);
                    Assert.That(Resources.FindObjectsOfTypeAll<Mesh>().Count(m => m.name.StartsWith("World Grid ")), Is.Zero);
                    Finish(true, "Actual scene Play: unit cells, placement/support, enclosed-room heater, UI/mover/portal regressions, gas source input and spatial concentration gradient, gas/UI render, actual Save/Load buttons, candidate rejection without live mutation, resumed movement/heater, repeated replacement, actual debug +1/+10/+100 clicks and gas propagation, overlay growth/shrink/replacement/resize; actual boundary batch UI and dynamic mist definition; simultaneous sources/ventilation after door opening and wall demolition; metadata save/load; temperature-only overlay skip; cleanup PASS.");
                }
            }
            catch (Exception exception) { Finish(false, exception.ToString()); }
        }

        private static GridWorld CreateHealthWard()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(12, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Construction.Workforce.TryAdd("ward-doctor", new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("ward-patient", new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Bodies.TrySever("ward-patient", "hand:left"), Is.True);
            Assert.That(world.Construction.TryAddSupply("ward-stock",new CellCoord(1,0),8,out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("ward-stock","item:work-hand",1), Is.True);
            return world;
        }

        private static void InspectKitchen()
        {
            Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(2, 0))), Is.True);
            SelectTool("facility-inspect");
        }

        private static void AdvanceDiningTo(ShopPhase wanted, bool prepared)
        {
            for (int i = 0; i < 800; i++)
            {
                var diner = host.World.Shops.Customers.Single();
                if (diner.Phase == wanted && diner.MealPrepared == prepared)
                {
                    InspectKitchen();
                    var status = host.GetComponent<UIDocument>().rootVisualElement.Q<Label>("dining-status").text;
                    Assert.That(status, Does.Contain("stew").And.Contain("table"));
                    return;
                }
                host.World.Tick(.1, host.EnvironmentInputs);
            }
            Assert.Fail($"The diner did not reach {wanted} with prepared={prepared}.");
        }

        private static void FinishEscortCapture()
        {
            InputSystem.RemoveDevice(simulatedMouse); simulatedMouse = null;
            host.WorldCamera.targetTexture = null; Object.Destroy(host.gameObject);
            nextFrame = Time.frameCount + 3; phase = 47;
        }

        private static void BeginEscortFrames(string prefix)
        {
            escortFramePrefix = prefix;
            escortFrame = 0;
            File.WriteAllText(EvidencePath(prefix + "-frames.tsv"), "frame\tstage\tguardX\tprisonerX\tprisonX\n");
        }

        private static void WriteEscortFrame(string stage, CellCoord guard, CellCoord prisoner)
        {
            var center = new CellCoord((guardStart.X + escortGoal.X) / 2, (guardStart.Y + escortGoal.Y) / 2);
            var halfPath = (host.Coordinates.GetCellCenterWorld(escortGoal) - host.Coordinates.GetCellCenterWorld(guardStart)) * .5f;
            float aspect = (float)renderTarget.width / renderTarget.height;
            host.WorldCamera.orthographicSize = Mathf.Max(1.1f, Mathf.Abs(halfPath.y) + 1.1f, (Mathf.Abs(halfPath.x) + 1.1f) / aspect);
            CaptureVisitingCharacter($"{escortFramePrefix}-{escortFrame:D3}.png", center);
            File.AppendAllText(EvidencePath(escortFramePrefix + "-frames.tsv"), $"{escortFrame}\t{stage}\t{guard.X}\t{prisoner.X}\t{escortGoal.X}\n");
            escortFrame++;
        }

        private static void FocusOnMember(CellCoord cell)
        {
            var center = host.Coordinates.GetCellCenterWorld(cell);
            var camera = host.WorldCamera;
            camera.transform.position = new Vector3(center.x, center.y, camera.transform.position.z);
            camera.orthographicSize = .72f;
        }

        private static void CaptureVisitingCharacter(string fileName, CellCoord cell)
        {
            var camera = host.WorldCamera;
            var rect = camera.rect;
            var position = camera.transform.position;
            try
            {
                var center = host.Coordinates.GetCellCenterWorld(cell);
                camera.transform.position = new Vector3(center.x, center.y, position.z);
                camera.rect = new Rect(0, 0, 1, 1);
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = renderTarget });
                CaptureDiningRoom(fileName);
            }
            finally { camera.rect = rect; camera.transform.position = position; }
        }

        private static void CaptureDiningRoom(string fileName)
        {
            var previous = RenderTexture.active;
            var area = host.WorldCamera.pixelRect;
            var texture = new Texture2D((int)area.width, (int)area.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = renderTarget;
                texture.ReadPixels(new Rect((int)area.x, (int)area.y, texture.width, texture.height), 0, 0);
                texture.Apply();
                Assert.That(texture.GetPixels32().Count(c => c.r > 100 && c.g > 80 && c.b < 170), Is.GreaterThan(20),
                    "The game camera must render colored fixtures and characters.");
                File.WriteAllBytes(EvidencePath(fileName), texture.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
        }

        private static void SelectTool(string name, bool remainsChosen = true)
        {
            var button = host.GetComponent<UIDocument>().rootVisualElement.Q<Button>(name);
            Assert.That(button, Is.Not.Null);
            Assert.That(button.worldBound.width, Is.GreaterThan(0), "UI control must be laid out: " + name);
            using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = button; button.SendEvent(evt); }
            if (remainsChosen) Assert.That(button.ClassListContains("chosen"), Is.True, "Submit event must activate the actual UI button.");
        }

        private static void CaptureUi(string fileName = "grid-controls.png", VisualElement detail = null, VisualElement includeAbove = null,
            int padding = 8, bool clearOffscreen = false)
        {
            var target = uiTarget;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var toolbarBounds = root.Q("toolbar").worldBound;
            if (detail == null)
                File.WriteAllText(EvidencePath("grid-ui-layout.txt"), $"root={root.worldBound}; toolbar={toolbarBounds}; panel={root.panel.visualTree.worldBound}; screen={Screen.width}x{Screen.height}\n");
            Assert.That(root.worldBound.height, Is.GreaterThan(0), "Custom theme must stretch the document root.");
            if (detail == null) Assert.That(toolbarBounds.yMin, Is.GreaterThanOrEqualTo(0), "Toolbar must be on screen.");
            if (clearOffscreen)
            {
                // A transparent game HUD normally composites over the camera. This QA target contains only UI.
                var active = RenderTexture.active;
                try { RenderTexture.active = target; GL.Clear(true, true, new Color(.045f, .07f, .09f, 1f)); }
                finally { RenderTexture.active = active; }
            }
            RenderOffscreenPanels();
            var previous = RenderTexture.active;
            var area = new Rect(0, 0, target.width, target.height);
            if (detail != null)
            {
                var bounds = detail.worldBound;
                if (includeAbove != null) bounds.yMin = Mathf.Min(bounds.yMin, includeAbove.worldBound.yMin);
                float rightEdge = detail.name == "shelf-settings" ? detail.Q<Button>("shelf-apply").worldBound.xMax : bounds.xMax;
                float scale = target.width / root.panel.visualTree.worldBound.width;
                int left = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - padding) * scale));
                int right = Mathf.Min(target.width, Mathf.CeilToInt((rightEdge + padding) * scale));
                int top = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - padding) * scale));
                int bottom = Mathf.Min(target.height, Mathf.CeilToInt((bounds.yMax + padding) * scale));
                Assert.That(bottom, Is.GreaterThan(top));
                Assert.That(right, Is.GreaterThan(left));
                area = new Rect(left, target.height - bottom, right - left, bottom - top);
            }
            var texture = new Texture2D((int)area.width, (int)area.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target; texture.ReadPixels(area, 0, 0); texture.Apply();
                int visible = texture.GetPixels32().Count(c => c.r > 40 || c.g > 40 || c.b > 40);
                Assert.That(visible, Is.GreaterThan(500), "UI render target must contain visible controls.");
                File.WriteAllBytes(EvidencePath(fileName), texture.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
        }

        private static void RenderOffscreenPanels()
        {
            // Batch Editor does not repaint a Game View. Use the real offscreen panel renderer.
            var renderer = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility", true);
            renderer.GetMethod("RepaintPanels", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { true });
            renderer.GetMethod("RenderOffscreenPanels", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Invoke(null, null);
        }

        private static void QueueCell(CellCoord cell, bool pressed)
        {
            Vector3 screen = host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(cell));
            var state = new MouseState { position = new Vector2(screen.x, screen.y) };
            if (pressed) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(simulatedMouse, state);
        }

        private static void CaptureAndCheckPixels(string fileName = "grid-sandbox.png", bool checkSelection = true, bool checkGas = false)
        {
            var previous = RenderTexture.active;
            var texture = new Texture2D(renderTarget.width, renderTarget.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = renderTarget;
                texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                texture.Apply();
                Vector3 selectedPixel = host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(new CellCoord(4, 1)));
                Color color = texture.GetPixel((int)selectedPixel.x, (int)selectedPixel.y);
                if (checkSelection) Assert.That(color.r, Is.GreaterThan(color.b + 0.2f), "Selected cell must be rendered gold.");
                if (checkGas)
                {
                    Color ReadCell(int x)
                    {
                        var p = host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(new CellCoord(x, 0)));
                        return texture.GetPixel((int)p.x, (int)p.y);
                    }
                    var gas = ReadCell(2); var clear = ReadCell(1);
                    Assert.That(gas.g - gas.r, Is.GreaterThan(clear.g - clear.r + .12f), "Toxic cell must be visibly greener than its empty neighbor.");
                }
                File.WriteAllBytes(EvidencePath(fileName), texture.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(texture); }
        }

        private static void Finish(bool passed, string detail)
        {
            SessionState.SetBool(ActiveKey, false);
            if (simulatedMouse != null) InputSystem.RemoveDevice(simulatedMouse);
            if (previousInputSettings != null) InputSystem.settings = previousInputSettings;
            if (verificationInputSettings != null) Object.DestroyImmediate(verificationInputSettings);
            if (capturedPanel != null) capturedPanel.targetTexture = previousUiTarget;
            if (uiTarget != null) { uiTarget.Release(); Object.DestroyImmediate(uiTarget); }
            if (renderTarget != null) { renderTarget.Release(); Object.DestroyImmediate(renderTarget); }
            File.WriteAllText(EvidencePath("grid-play.txt"), (passed ? "PASS\n" : "FAIL\n") + detail);
            Debug.Log("GRID_SANDBOX_PLAY=" + (passed ? "PASS" : "FAIL") + "\n" + detail);
            EditorApplication.Exit(passed ? 0 : 1);
        }

        private static void RequireBatch()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Use the isolated Editor batch launcher.");
        }
        private static string EvidencePath(string fileName) => Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), fileName);
        private static void SetReference(Object target, string property, Object value)
        {
            Assert.That(value, Is.Not.Null, "Missing reference: " + property);
            var serialized = new SerializedObject(target);
            serialized.FindProperty(property).objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
