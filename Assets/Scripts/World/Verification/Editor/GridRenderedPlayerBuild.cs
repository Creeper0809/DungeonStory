using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class GridRenderedPlayerBuild
    {
        private static void VerifyFrameBudgetForBatch()
        {
            string output = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (!Application.isBatchMode || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("An isolated batch with an explicit output directory is required.");
            DungeonStory.Tests.WorldContracts.NavigationRoutesTests.ActivityFacilityBatchReturnsEveryCostIncludingUnreachableAndMissingInputs();
            DungeonStory.Tests.WorldContracts.NavigationRoutesTests.ActivityFacilitySelectionDoesNotReplaceAnAssignedWorkRouteOrItsMaterialReservation();
            DungeonStory.Tests.WorldContracts.AuditResidentQueryTests.FailedDiningQueriesReportAllocationAndKeepTheirWorldOwner();
            DungeonStory.Tests.WorldContracts.AuditResidentQueryTests.DiningQueryClearsAfterExceptionAndRejectsSameWorldReentry();
            DungeonStory.Tests.WorldContracts.AuditResidentQueryTests.DeferredDiningDecisionsPreserveQueriesAndNeeds();
            new DungeonStory.Tests.WorldContracts.RenderedClockContractTests().StallsRetainTimePauseDebtAndPreserveMealConsumption();
            var food = new DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests();
            food.FoodSecuritySharesOneSearchAcrossBlockedStoresAndRechecksAfterOpening();
            food.FoodSecurityRejectsEmptySuppliesBeforeRoutingAndResumesItsPhysicalPickup();
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "frame-budget-contracts.txt"),
                "PASS batched route costs, current route/reservation preservation, dining query/reentry, deferred choices/needs, frame debt/pause/meal conservation/reload, food pickup candidates.\n");
        }

        public static void RunForBatch()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_BUDGET_DINING_PROBE") == "1")
            {
                var breakdownChecks = new DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests();
                breakdownChecks.ComfortMeetingRetainsItsRouteAndRechecksRelocatedHelperAndBlockedAccess();
                breakdownChecks.QuietSearchRechecksMovedCrowdsUsingTheSameManhattanThreshold();
                Debug.Log("BREAKDOWN_SEARCH_CONTRACTS=PASS");
                DungeonStory.Tests.WorldContracts.PatronageTests.DepartedPatronKeepsPhysicalEquipmentAndCapacityAcrossJsonRestore();
                Debug.Log("DEPARTED_PATRON_EQUIPMENT_RESTORE=PASS");
                DungeonStory.World.Presentation.DemoOperatingVerification.ProbeDiningAccess(
                    AssetDatabase.LoadAssetAtPath<DungeonStory.World.Presentation.DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"),
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_CHECKPOINT"),
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT"),
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_BUDGET_STATE"));
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_RENDERED_PLAYERS") == "1")
                    RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_BUDGET_CHECK") == "1")
            { VerifyFrameBudgetForBatch(); return; }
            string output = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (!Application.isBatchMode || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("An isolated batch with an explicit QA output directory is required.");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_RELEASE_ONLY") == "1")
            {
                RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BLACK_SINEW") == "1")
                GridSandboxVerification.VerifyBlackSinewContracts();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DRAINAGE") == "1")
                DrainageAuthoring.EnsureAssets();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXCAVATION") == "1")
            {
                DungeonStory.Tests.WorldContracts.ExcavationContractTests.RunAll();
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "excavation-contracts.txt"), "PASS excavation and natural ledge public contracts.\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CONNECT_TRAIT_MODULES") == "1")
            {
                TraitModuleStarterAssetSetup.ConnectStarterTraitsToWorlds();
                GridSandboxVerification.VerifyModularTraits();
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_APPEND_PUBLISHED_IDENTITIES") == "1" &&
                !EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new BuildFailedException("Cannot append newly published content identities.");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FRAME_REGRESSION_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifySilhouette(Path.Combine(output, "silhouette-contracts.txt"));
                new DungeonStory.Tests.WorldContracts.RenderedClockContractTests().StallsRetainTimePauseDebtAndPreserveMealConsumption();
                File.WriteAllText(Path.Combine(output, "rendered-clock-contracts.txt"), "PASS retained frame debt, one work boundary, pause, rejected input, real meal/food conservation and restore.\n");
                var foodChecks = new DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests();
                foodChecks.FoodSecuritySharesOneSearchAcrossBlockedStoresAndRechecksAfterOpening();
                foodChecks.FoodSecurityRejectsEmptySuppliesBeforeRoutingAndResumesItsPhysicalPickup();
                foodChecks.EpisodeRunsItsRealActionAcrossRestoreAndReleasesControl(DungeonStory.World.Residents.ResidentBreakdownKind.FoodSecurityFixation);
                File.WriteAllText(Path.Combine(output, "food-source-routing-contracts.txt"), "PASS empty sources, shared unreachable search, opened route, cheapest pickup, real inventory, cancellation/restore episode.\n");
                DungeonStory.World.Presentation.FrameRegressionVisualVerification.Run(Path.Combine(output, "sky-contracts.txt"));
                DungeonStory.World.Presentation.FrameRegressionVisualVerification.RunSurface(Path.Combine(output, "surface-contracts.txt"));
                DungeonStory.World.Presentation.FrameRegressionVisualVerification.RunSliced(Path.Combine(output, "sliced-sky-contracts.txt"));
                DungeonStory.World.Presentation.FrameRegressionVisualVerification.VerifyContactShadows(Path.Combine(output, "contact-shadow-contracts.txt"));
                var exposureWorld = DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests.CreateScenario(DungeonStory.World.Residents.ResidentBreakdownKind.FoodBinge);
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyRainExposureReuse(exposureWorld,
                    DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests.ScenarioActor, Path.Combine(output, "rain-exposure-contracts.txt"));
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifySharedBatchAtlas(exposureWorld,
                    DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests.ScenarioActor, Path.Combine(output, "shared-atlas-contracts.txt"));
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_BREAKDOWN_RETRY_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var checks = new System.Collections.Generic.List<string>(GridSandboxVerification.RunContractFixture(
                    typeof(DungeonStory.Tests.WorldContracts.ResidentBreakdownEpisodeTests)));
                checks.AddRange(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.RestrictedNavigationTests)));
                File.WriteAllLines(Path.Combine(output, "breakdown-retry-contracts.txt"), checks);
                foreach (var check in checks)
                    if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_RENDERED_PLAYERS") == "1")
            {
                RefreshCampaignPlayersForBatch();
                return;
            }
            string navigationProbe = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NAV_LAYOUT_PROBE");
            if (navigationProbe == "1" || navigationProbe == "build")
            {
                NavigationLayoutProbe.Run(output);
                if (navigationProbe == "1") return;
            }
            string dataOrientedCheck = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DATA_ORIENTED_CHECK");
            if (dataOrientedCheck == "1" || dataOrientedCheck == "sleep" || dataOrientedCheck == "navigation")
            {
                Directory.CreateDirectory(output);
                var checks = new System.Collections.Generic.List<string>();
                foreach (var type in dataOrientedCheck == "sleep"
                    ? new[] { typeof(DungeonStory.Tests.WorldContracts.SleepSelectionContractTests) }
                    : dataOrientedCheck == "navigation"
                    ? new[] { typeof(DungeonStory.Tests.WorldContracts.NavigationRoutesTests), typeof(DungeonStory.Tests.WorldContracts.NavigationCacheTests) }
                    : new[] {
                    typeof(DungeonStory.Tests.WorldContracts.NavigationRoutesTests),
                    typeof(DungeonStory.Tests.WorldContracts.NavigationCacheTests),
                    typeof(DungeonStory.Tests.WorldContracts.SleepSelectionContractTests),
                    typeof(DungeonStory.Tests.WorldContracts.ResidentSelfCareTests),
                    typeof(DungeonStory.Tests.WorldContracts.DefenseContractTests),
                    typeof(DungeonStory.Tests.WorldContracts.DefenseAreaContractTests),
                    typeof(DungeonStory.Tests.WorldContracts.DefenseTuningContractTests) })
                    checks.AddRange(GridSandboxVerification.RunContractFixture(type));
                File.WriteAllLines(Path.Combine(output, "data-oriented-contracts.txt"), checks);
                foreach (var check in checks)
                    if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DINING_CULTURE_BUILD") == "1")
            {
                GridSandboxVerification.VerifyDiningCultureContracts();
                if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                    throw new BuildFailedException("Cannot register the dining culture content identities.");
                RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_QUEST_TRAP_BUILD") == "1")
            {
                GridSandboxVerification.VerifyQuestTrapContracts();
                if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                    throw new BuildFailedException("Cannot register the new quest and trap content identities.");
                RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GUERILLA_CHECK") == "1")
            {
                GuerillaContainerContentAuthoring.Run();
                Directory.CreateDirectory(output);
                var checks = new System.Collections.Generic.List<string>();
                foreach (var type in new[] { typeof(DungeonStory.Tests.WorldContracts.GuerillaContainerTests), typeof(DungeonStory.Tests.WorldContracts.GuerillaProductTransferTests) })
                    checks.AddRange(GridSandboxVerification.RunContractFixture(type));
                File.WriteAllLines(Path.Combine(output,"guerilla-contracts.txt"),checks);
                foreach (var check in checks) if (check.StartsWith("FAIL ",StringComparison.Ordinal)) throw new InvalidOperationException(check);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_CAMPAIGN_PLAYERS") == "1") RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAPITAL_AUTHOR") == "1") CapitalSupplyContentAuthoring.Configure();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAPITAL_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var checks = new System.Collections.Generic.List<string>();
                foreach (var type in new[] { typeof(DungeonStory.Tests.WorldContracts.CapitalSupplyTests), typeof(DungeonStory.Tests.WorldContracts.FortRecruitmentTests),
                    typeof(DungeonStory.Tests.WorldContracts.CampaignPacingTests) })
                    checks.AddRange(GridSandboxVerification.RunContractFixture(type));
                File.WriteAllLines(Path.Combine(output, "capital-supply-contracts.txt"), checks);
                foreach (var check in checks) if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_CAMPAIGN_PLAYERS") == "1") RefreshCampaignPlayersForBatch();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAMPAIGN_AUTHOR") == "1") CampaignContentAuthoring.Configure();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RECRUITMENT_SHARED_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var checks = new System.Collections.Generic.List<string>();
                foreach (var type in new[] { typeof(DungeonStory.Tests.WorldContracts.FortRecruitmentTests), typeof(DungeonStory.Tests.WorldContracts.ProductionOrderTests),
                    typeof(DungeonStory.Tests.WorldContracts.MixedProductionOrderTests), typeof(DungeonStory.Tests.WorldContracts.BuffetPlanTests),
                    typeof(DungeonStory.Tests.WorldContracts.ProductionInterruptionTests) })
                    checks.AddRange(GridSandboxVerification.RunContractFixture(type));
                File.WriteAllLines(Path.Combine(output, "shared-production-contracts.txt"), checks);
                foreach (var check in checks) if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RECRUITMENT_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var checks = GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.FortRecruitmentTests));
                File.WriteAllLines(Path.Combine(output, "recruitment-contracts.txt"), checks);
                foreach (var check in checks) if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAMPAIGN_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var results = new System.Collections.Generic.List<string>();
                results.AddRange(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.CampaignProgressTests)));
                results.AddRange(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.CampaignPacingTests)));
                results.AddRange(GridSandboxVerification.RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.CampaignWorldTests)));
                File.WriteAllLines(Path.Combine(output,"campaign-contracts.txt"),results);
                if(results.Exists(r=>r.StartsWith("FAIL ",StringComparison.Ordinal)))throw new InvalidOperationException("Campaign contract preflight failed.");
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAMPAIGN_CHECK_ONLY")=="1")return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DYNAMIC_ROUTE_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                var results = new System.Collections.Generic.List<string>();
                foreach (var type in new[] { typeof(DungeonStory.Tests.WorldContracts.NavigationCacheTests),
                    typeof(DungeonStory.Tests.WorldContracts.NavigationRoutesTests), typeof(DungeonStory.Tests.WorldContracts.FireSimulationTests),
                    typeof(DungeonStory.Tests.WorldContracts.DynamicRouteWorldTests), typeof(DungeonStory.Tests.WorldContracts.GroundHaulRoutingContractTests) })
                    results.AddRange(GridSandboxVerification.RunContractFixture(type));
                void Check(string name, Action action)
                {
                    try { action(); results.Add("PASS " + name); }
                    catch (Exception e) { results.Add("FAIL " + name + " " + e); }
                }
                Check("mixed ground load 8 + mass and JSON restore", () => DungeonStory.Tests.WorldContracts.ConstructionAccessTests.MixedGroundPickupHonorsTheRemainingMass(8, 8));
                Check("mixed ground load 9 + mass and JSON restore", () => DungeonStory.Tests.WorldContracts.ConstructionAccessTests.MixedGroundPickupHonorsTheRemainingMass(9, 8));
                Check("physical water cargo and loaded JSON restore", DungeonStory.Tests.WorldContracts.FireWorldTests.ResidentsCarryPhysicalWaterAndExtinguishAfterLoadedJsonRestore);
                Check("water cancellation before/after pickup", DungeonStory.Tests.WorldContracts.FireWorldTests.CancellationBeforeAndAfterPickupKeepsWaterAndReleasesTheOriginalClaim);
                Check("healthy resident still escapes flames", DungeonStory.Tests.WorldContracts.FireExposureWorldTests.DefaultMovementRejectsFlamesAndResidentFindsRefuge);
                Check("recovered carry capacity retries unchanged heavy ground job", DungeonStory.Tests.WorldContracts.ConstructionAccessTests.RecoveredCarryCapacityRetriesAnUnchangedHeavyGroundJob);
                File.WriteAllLines(Path.Combine(output, "dynamic-route-contracts.txt"), results);
                foreach (string result in results)
                    if (result.StartsWith("FAIL ", StringComparison.Ordinal))
                        throw new BuildFailedException("Dynamic route public contract failed: " + result);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DYNAMIC_ROUTE_CHECK_ONLY") == "1") return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MAINTENANCE_CHECK") == "1")
            {
                Directory.CreateDirectory(output);
                DungeonStory.Tests.WorldContracts.StagedConstructionTests.Verify();
                DungeonStory.Tests.WorldContracts.FacilityMaintenanceWorldTests.Verify();
                File.WriteAllText(Path.Combine(output, "maintenance-preflight.txt"),
                    "PASS StagedConstructionTests.Verify: 4 public contracts\nPASS FacilityMaintenanceWorldTests.Verify: 10 public contracts including concurrent facility restocking and repair\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_SAFETY_CHECK") == "1")
            {
                DungeonStory.Tests.WorldContracts.FireSafetyWorldTests.DestroyedCustomerBedReleasesSleepAndPreservesOnlyUnconsumedSupply(false);
                DungeonStory.Tests.WorldContracts.FireSafetyWorldTests.DestroyedCustomerBedReleasesSleepAndPreservesOnlyUnconsumedSupply(true);
                DungeonStory.Tests.WorldContracts.FireSafetyWorldTests.DestroyedPrisonRejectsNewCaptivesPreservesCustodyAndStopsEscort(false);
                DungeonStory.Tests.WorldContracts.FireSafetyWorldTests.DestroyedPrisonRejectsNewCaptivesPreservesCustodyAndStopsEscort(true);
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "fire-customer-bed-contracts.txt"),
                    "PASS customer bed destruction before arrival preserves unconsumed supply and restores\nPASS customer bed destruction during sleep does not replay consumption and restores\nPASS destroyed prison rejects admission and preserves existing custody across restore\nPASS destroyed prison suspends escort and preserves waiting prisoner across restore\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_JOURNAL_CHECK") == "1")
            {
                DungeonStory.Tests.WorldContracts.FireWorldTests.ResidentsCarryPhysicalWaterAndExtinguishAfterLoadedJsonRestore();
                DungeonStory.Tests.WorldContracts.FireWorldTests.CancellationBeforeAndAfterPickupKeepsWaterAndReleasesTheOriginalClaim();
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "fire-journal-contracts.txt"),
                    "PASS completed once across loaded JSON restore\nPASS cancelled work has no completion record\n");
            }
            string folder = Path.GetFullPath(Path.Combine(output, "Player"));
            string qaRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Artifacts/QA")) + Path.DirectorySeparatorChar;
            if (!folder.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase) || Directory.Exists(folder))
                throw new InvalidOperationException("Select a fresh Player directory under Artifacts/QA.");
            string player = Path.Combine(folder, "DungeonStory.exe");
            string seed = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RENDERED_PLAYER_SEED");
            if (!string.IsNullOrWhiteSpace(seed))
            {
                seed = Path.GetFullPath(seed);
                if (!seed.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(seed, "DungeonStory.exe")))
                    throw new InvalidOperationException("Scripts-only seed must be an existing QA Player of the same scene and content.");
                foreach (string source in Directory.EnumerateFiles(seed, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(folder, source.Substring(seed.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(source, destination, false);
                }
            }
            BuildPlayer(player,System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GC_DEVELOPMENT")=="1", !string.IsNullOrWhiteSpace(seed));
        }

        public static void RefreshCampaignPlayersForBatch()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("An isolated batch is required.");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_ROUTE_CHECK") == "1")
            {
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.VerifyCostOnlyQueries();
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.ActivityFacilitySelectionUsesTheActualRouteAndExcludesUnreachableCandidates();
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.ActivityFacilitySelectionDoesNotReplaceAnAssignedWorkRouteOrItsMaterialReservation();
                DungeonStory.Tests.WorldContracts.NearestCookStationTests.Verify();
                Debug.Log("DEMO_ROUTE_REFRESH_CONTRACTS=PASS");
            }
            string qaRoot=Path.GetFullPath(Path.Combine(Application.dataPath,"../Artifacts/QA"))+Path.DirectorySeparatorChar;
            foreach(var entry in new[]{("DUNGEONSTORY_QA_RELEASE_PLAYER",false),("DUNGEONSTORY_QA_DEVELOPMENT_PLAYER",true)})
            {
                if (!entry.Item2 && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_DEVELOPMENT_ONLY") == "1") continue;
                if (entry.Item2 && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_RELEASE_ONLY") == "1") continue;
                string target=System.Environment.GetEnvironmentVariable(entry.Item1);
                if(string.IsNullOrWhiteSpace(target))throw new InvalidOperationException("Missing existing QA Player: "+entry.Item1);
                target=Path.GetFullPath(target);
                if(!target.StartsWith(qaRoot,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(target)!="DungeonStory.exe"||!File.Exists(target))
                    throw new InvalidOperationException("Only an explicitly selected existing QA Player can be refreshed: "+target);
                BuildPlayer(target,entry.Item2,
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REFRESH_SCRIPTS_ONLY") == "1");
            }
        }

        private static void BuildPlayer(string player,bool development, bool scriptsOnly = false)
        {
            // Development Players enable native frame timing automatically. Keep the
            // normal project/Release path free of CPU/GPU timing collection overhead.
            PlayerSettings.enableFrameTimingStats = false;
            // A scripts-only QA build deliberately reuses the seed's scene/content bundles.
            // Addressables' separate SBP compile otherwise discards extraScriptingDefines and
            // can overwrite only some of the QA assemblies while BuildPlayer is compiling.
            const string addressableBuildPreference = "Addressables.BuildAddressablesWithPlayerBuild";
            bool hadPreference = EditorPrefs.HasKey(addressableBuildPreference);
            bool previousPreference = EditorPrefs.GetBool(addressableBuildPreference, true);
            bool reuseAddressableContent = scriptsOnly || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REUSE_ADDRESSABLE_CONTENT") == "1";
            BuildReport report;
            try
            {
                if (reuseAddressableContent)
                {
                    EditorPrefs.SetBool(addressableBuildPreference, false);
                    Debug.Log("QA build: reusing unchanged Addressables bundles; directly referenced scene assets still follow BuildPlayer options. Addressables rebuild disabled for this call.");
                }
                string scene = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_LATE_DUNGEON") == "1" ? LateDungeonAuthoring.PrepareScene() :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_COMBAT_COMPOSITION") == "1" ? CombatCompositionPerformanceBuild.PrepareScene() :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_OPERATION") == "1"
                    ? DemoOperatingPlayerBuild.PrepareScene() : "Assets/Scenes/GridSandbox.unity";
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { scene },
                locationPathName = player,
                target = BuildTarget.StandaloneWindows64,
                subtarget = (int)StandaloneBuildSubtarget.Player,
                options = BuildOptions.StrictMode | (development ? BuildOptions.Development : BuildOptions.None) | (scriptsOnly ? BuildOptions.BuildScriptsOnly : BuildOptions.None),
                extraScriptingDefines = new[] { "DUNGEONSTORY_GRID_RENDERED_QA" }
                });
            }
            finally
            {
                if (reuseAddressableContent)
                {
                    if (hadPreference) EditorPrefs.SetBool(addressableBuildPreference, previousPreference);
                    else EditorPrefs.DeleteKey(addressableBuildPreference);
                    Debug.Log("QA Addressables build preference restored.");
                }
            }
            if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0 || !File.Exists(player))
                throw new BuildFailedException("GridSandbox Player build failed: " + report.summary.result);
            Debug.Log("GRID_RENDERED_PLAYER_BUILD=PASS " + player);
        }
    }
}
