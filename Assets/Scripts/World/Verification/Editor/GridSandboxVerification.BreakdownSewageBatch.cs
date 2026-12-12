using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyBreakdownSewageBatch()
        {
            RequireBatch();
            PrimitiveCareAuthoring.Install();
            SanitationAuthoring.Install();
            ResidentBreakdownAuthoring.Install();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"),Is.True);
            var rows=new List<string>();
            foreach(var type in new[]{typeof(ResidentBreakdownEpisodeTests),typeof(SewageTreatmentContractTests),
                typeof(RestrictedNavigationTests),typeof(FacilityServiceEligibilityTests),typeof(RestaurantContractTests),
                typeof(TacticalControlTests)})
            {
                rows.AddRange(RunContractFixture(type));
                File.WriteAllLines(EvidencePath("contracts.txt"),rows);
            }
            Assert.That(rows.Count,Is.GreaterThan(30));
            Assert.That(rows.All(row=>row.StartsWith("PASS ",StringComparison.Ordinal)),Is.True,
                string.Join("\n",rows.Where(row=>!row.StartsWith("PASS ",StringComparison.Ordinal))));
            VerifyMovementPresentationAndRescue();
        }

        public static void VerifyMovementPresentationAndRescue()
        {
            RequireBatch();
            MedicalOperationTests.RescueRestoresInTransitAndAtBedThenReleasesSeatOnRecovery();
            File.WriteAllText(EvidencePath("rescue-contract.txt"),"PASS MedicalOperationTests.RescueRestoresInTransitAndAtBedThenReleasesSeatOnRecovery\n");
            var motionWorld=ResidentBreakdownEpisodeTests.CreateScenario(DungeonStory.World.Residents.ResidentBreakdownKind.FoodBinge);
            DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyMotion(motionWorld,
                ResidentBreakdownEpisodeTests.ScenarioActor,EvidencePath("motion-contracts.txt"));
        }

        public static void VerifyVisitorRaidMovement()
        {
            RequireBatch();
            var rows=new List<string>();
            foreach(var type in new[]{typeof(RaidObjectiveContractTests),typeof(DefenseContractTests),typeof(TacticalControlTests),typeof(RestaurantContractTests),typeof(ShopTransactionTests),typeof(CustomerWaterNavigationContractTests)})
            {
                rows.AddRange(RunContractFixture(type));
                File.WriteAllLines(EvidencePath("role-movement-contracts.txt"),rows);
            }
            Assert.That(rows.All(row=>row.StartsWith("PASS ",StringComparison.Ordinal)),Is.True,
                string.Join("\n",rows.Where(row=>!row.StartsWith("PASS ",StringComparison.Ordinal))));
        }
    }
}
