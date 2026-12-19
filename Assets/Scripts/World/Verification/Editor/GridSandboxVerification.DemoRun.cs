using System.IO;
using DungeonStory.Tests.WorldContracts;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyDemoRun()
        {
            RequireBatch();
            string results = EvidencePath("demo-run.txt");
            DemoSaveContractTests.Run();
            File.WriteAllText(results, "PASS protected original, explicit save replacement, validation failure, backup and legacy saves.\n");
            var failures = new System.Collections.Generic.List<System.Exception>();
            Check(FacilityUpgradeFeatureContractTests.UpgradePermissionIsExplicitReusableAndSurvivesDefinitionCopy, "facility upgrade feature and copies");
            Check(FacilityUpgradeFeatureContractTests.UpgradeWithoutAWorkStationRejectsBeforePublishingTheDefinition, "invalid upgrade workstation rejected");
            Check(FacilityUpgradeFeatureContractTests.TwoUpgradeFeaturesRejectBeforePublishingTheDefinition, "duplicate upgrade rejected");
            Check(FacilityUpgradeContractTests.Run, "facility-only upgrade commands and save compatibility");
            Check(AutomaticProductionWorldTests.ProductionReadinessUsesAuthoritativeMaterialsAndReservedBatches, "production material shortages and held work");
            Check(AutomaticProductionWorldTests.ProductionReadinessReportsPowerAndWorkerBlockers, "power and worker blockers");
            Check(() => ProductionIncomingSpaceTests.IncomingDeliveryBlocksPositiveGrowthInContinuousAndOrderedModes(false), "continuous output space and incoming cargo");
            Check(() => ProductionIncomingSpaceTests.IncomingDeliveryBlocksPositiveGrowthInContinuousAndOrderedModes(true), "ordered output space and incoming cargo");
            Check(MultiFluidRecipeContractTests.ProductionReadinessReportsNamedFluidShortages, "named reservoir shortages");
            Check(DemoGoalContractTests.Run, "goal binding, protection, reload, loss and stopped simulation");
            Check(VerifyDemoPlate, "controlled production, delivery, research and demo completion");
            if (failures.Count > 0) throw new System.AggregateException(failures);

            void Check(System.Action verify, string phase)
            {
                try { verify(); File.AppendAllText(results, "PASS " + phase + "\n"); }
                catch (System.Exception error)
                {
                    File.AppendAllText(results, "FAIL " + phase + "\n" + error + "\n");
                    failures.Add(error);
                }
            }
        }
    }
}
