using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class HealthExpansionVerification
    {
        public static void VerifyContracts() => Verify(new[] { typeof(BodyHealthExpansionContractTests), typeof(ContactTransmissionContractTests), typeof(PregnancyComplicationContractTests),
            typeof(IngestionHealthTests), typeof(HealthBodyContractTests), typeof(ReproductiveMedicineTests), typeof(MedicalRequestContractTests), typeof(IndividualPreservationContractTests), typeof(WorldTransmissionContractTests),
            typeof(BodyTissueContractTests), typeof(IndividualExchangeContractTests), typeof(OrganMedicalContractTests), typeof(CaptiveMedicalRequestContractTests), typeof(SubstanceCareContractTests), typeof(AutomaticMedicationContractTests) });

        public static void VerifyTransmission() => Verify(new[] { typeof(WorldTransmissionContractTests) });
        public static void VerifyMedicalRequests() => Verify(new[] { typeof(MedicalRequestContractTests), typeof(WorldTransmissionContractTests) });
        public static void VerifyOrgans() => Verify(new[] { typeof(OrganMedicalContractTests) });
        public static void VerifyAutomaticMedication() => Verify(new[] { typeof(AutomaticMedicationContractTests) });
        public static void InstallContent()
        {
            HealthExpansionAuthoring.Install();
            Debug.Log("HEALTH_CONTENT_INSTALLED");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HEALTH_VERIFY") == "1") VerifyContracts();
        }

        private static void Verify(Type[] fixtures)
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Use the isolated verification launcher.");
            var checks = new List<string>();
            foreach (var fixture in fixtures)
                checks.AddRange(GridSandboxVerification.RunContractFixture(fixture));
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "health-contracts.txt"), checks);
            if (checks.Count == 0) throw new InvalidOperationException("No health contract tests executed.");
            foreach (var check in checks)
                if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
            Debug.Log("HEALTH_CONTRACTS=PASS cases=" + checks.Count);
        }
    }
}
