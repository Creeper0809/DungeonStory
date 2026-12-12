using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.ResourceSitesContracts;
using DungeonStory.Tests.WorldContracts;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class OverfittingRemediationVerification
    {
        internal static void VerifyFireWorkItems(string reportPath)
        {
            var changed = Legacy.LegacyFireWorkItemAuthoring.Apply();
            NUnit.Framework.Assert.That(Legacy.LegacyFireWorkItemAuthoring.Apply(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyFireWorkItemContracts(reportPath);
            File.AppendAllText(reportPath, "PASS explicit firefighting item-list migration; repeat unchanged: " + string.Join(", ", changed) + "\n");
        }

        internal static void VerifyResearchMaterials(string reportPath)
        {
            var changed = Legacy.LegacyResearchMaterialAuthoring.Apply();
            NUnit.Framework.Assert.That(Legacy.LegacyResearchMaterialAuthoring.Apply(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyResearchMaterialContracts(reportPath);
            File.AppendAllText(reportPath, "PASS explicit research sample-list migration; repeat unchanged: " + string.Join(", ", changed) + "\n");
        }

        internal static void VerifyMultiLiquids(string reportPath)
        {
            var changed = Legacy.LegacyNaturalLiquidAuthoring.Apply();
            NUnit.Framework.Assert.That(Legacy.LegacyNaturalLiquidAuthoring.Apply(), NUnit.Framework.Is.Empty);
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_SKIP_CONTRACTS") == "1")
                File.WriteAllText(reportPath, "NUnit not rerun in this rendering-only verification; use the preserved contract run results.\n");
            else GridSandboxVerification.VerifyMultiLiquidContracts(reportPath);
            File.AppendAllText(reportPath, "PASS explicit material/intake/precipitation/play/surface SO migration; repeat unchanged: " + string.Join(", ", changed) + "\n");
        }
        internal static void VerifyCustomActivities(string reportPath)
        {
            var changed = DiningCultureAssetSetup.MigrateActivityConditions();
            NUnit.Framework.Assert.That(DiningCultureAssetSetup.MigrateActivityConditions(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyCustomActivityContracts(reportPath);
            File.AppendAllText(reportPath, "PASS explicit existing practice/observation condition migration, repeat unchanged: " + string.Join(", ", changed) + "\n");
        }
        internal static void VerifyVisualMetadata(string reportPath)
        {
            var changed = Legacy.LegacyCharacterVisualAuthoring.Apply();
            NUnit.Framework.Assert.That(Legacy.LegacyCharacterVisualAuthoring.Apply(), NUnit.Framework.Is.Empty);
            File.WriteAllText(reportPath, "PASS scoped eight-style metadata conversion; repeat has no changes.\nChanged: " + string.Join(", ", changed) + "\n");
            DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifySilhouette(
                Path.Combine(Path.GetDirectoryName(reportPath), "visual-silhouettes.txt"));
        }
        internal static void VerifySpeciesSex(string reportPath) => GridSandboxVerification.VerifySpeciesSexContracts(reportPath);

        internal static void VerifyWorldSites(string reportPath)
        {
            Legacy.LegacyWorldSiteAuthoring.Migrate();
            NUnit.Framework.Assert.That(Legacy.LegacyWorldSiteAuthoring.Apply(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyWorldSiteContracts(reportPath);
        }

        internal static void VerifyRegionalWorld(string reportPath)
        {
            Legacy.LegacyRegionalFortAuthoring.Migrate();
            NUnit.Framework.Assert.That(Legacy.LegacyRegionalFortAuthoring.Apply(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyRegionalWorldContracts(reportPath);
        }

        internal static void VerifyExpeditionDefeat(string reportPath)
        {
            Legacy.LegacyFortOwnerAuthoring.Migrate();
            NUnit.Framework.Assert.That(Legacy.LegacyFortOwnerAuthoring.Apply(), NUnit.Framework.Is.Empty);
            GridSandboxVerification.VerifyExpeditionDefeatContracts(reportPath);
        }

        internal static void VerifyA3Objectives(string reportPath)
        {
            GridSandboxVerification.VerifyA3ObjectiveContracts(reportPath);
        }

        internal static void VerifyA3Gates(string reportPath)
        {
            Legacy.LegacyFortGateAuthoring.Migrate();
            Legacy.LegacyFortGateAuthoring.Migrate();
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var items = new HashSet<DungeonStory.World.Content.WorldItemSO>();
            var species = new HashSet<DungeonStory.World.Content.CharacterSpeciesSO>();
            using (var data = new UnityEditor.SerializedObject(catalog))
            {
                var list = data.FindProperty("items");
                for (int i = 0; i < list.arraySize; i++) items.Add((DungeonStory.World.Content.WorldItemSO)list.GetArrayElementAtIndex(i).objectReferenceValue);
                list = data.FindProperty("species");
                for (int i = 0; i < list.arraySize; i++) species.Add((DungeonStory.World.Content.CharacterSpeciesSO)list.GetArrayElementAtIndex(i).objectReferenceValue);
            }
            foreach (string path in new[] { "Assets/Settings/World/SandboxContent/East watch fortress.asset",
                "Assets/Settings/World/SandboxContent/Campaign/Supply fortress.asset", "Assets/Settings/World/SandboxContent/WorldMap/Human capital.asset" })
            {
                var source = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.FortressSiteSO>(path);
                NUnit.Framework.Assert.That(Legacy.LegacyFortGateAuthoring.Apply(source), NUnit.Framework.Is.Empty);
                var fort = DungeonStory.World.Content.CampaignContentCompiler.CompileFort(source, items.Contains,
                    value => species.Contains(value) ? value.Id : throw new ArgumentException("Unregistered fortress species: " + value));
                NUnit.Framework.Assert.That(fort.Layout.Gates.Count, NUnit.Framework.Is.EqualTo(1), path);
                var gate = fort.Layout.Gates[0];
                NUnit.Framework.Assert.That(gate.Id, NUnit.Framework.Is.EqualTo("main"));
                NUnit.Framework.Assert.That(gate.Outside, NUnit.Framework.Is.EqualTo(new DungeonStory.World.Spatial.CellCoord(6, 3)));
                NUnit.Framework.Assert.That(gate.Inside, NUnit.Framework.Is.EqualTo(new DungeonStory.World.Spatial.CellCoord(7, 3)));
                NUnit.Framework.Assert.That(gate.Lever, NUnit.Framework.Is.EqualTo(new DungeonStory.World.Spatial.CellCoord(7, 6)));
            }
            GridSandboxVerification.VerifyA3GateContracts(reportPath);
            File.AppendAllText(reportPath, "PASS original three authored fortresses explicitly compile the same main gate coordinates; repeated migration changes nothing.\n");
        }

        internal static void VerifyA3Generation(string reportPath)
        {
            Legacy.LegacyGasContentAuthoring.Migrate();
            Legacy.LegacyHostileSpeciesAuthoring.Migrate();
            Legacy.LegacyTerrainResourceAuthoring.Migrate();
            VerifyEmptyResourceMigration();
            GridSandboxVerification.VerifyA3GenerationContracts(reportPath);
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(reportPath), "generation-selection.txt"),
                DungeonStory.World.Presentation.GenerationSelectionVerification.Verify());
        }

        private static void VerifyEmptyResourceMigration()
        {
            var source = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Authoring.LocalTerrainProfileSO>("Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset");
            NUnit.Framework.Assert.That(Legacy.LegacyTerrainResourceAuthoring.Apply(source), NUnit.Framework.Is.Empty);
            var profile = UnityEngine.Object.Instantiate(source);
            string path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath("Assets/OverfittingEmptyResourceProfile.asset");
            bool created = false;
            try
            {
                using (var settings = new UnityEditor.SerializedObject(profile))
                { settings.FindProperty("resourceRules").arraySize = 0; settings.ApplyModifiedPropertiesWithoutUndo(); }
                UnityEditor.AssetDatabase.CreateAsset(profile, path); created = true;
                NUnit.Framework.Assert.That(Legacy.LegacyTerrainResourceAuthoring.Apply(profile), NUnit.Framework.Is.Empty);
                NUnit.Framework.Assert.That(profile.ResourceOptions, NUnit.Framework.Is.Empty, "An authored empty list must survive migration.");
            }
            finally
            {
                if (created) NUnit.Framework.Assert.That(UnityEditor.AssetDatabase.DeleteAsset(path), NUnit.Framework.Is.True, path);
                else UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        internal static void VerifyA3Species(string reportPath)
        {
            Legacy.LegacyGasContentAuthoring.Migrate();
            Legacy.LegacyHostileSpeciesAuthoring.Migrate();
            GridSandboxVerification.VerifyA3SpeciesContracts(reportPath);
        }

        internal static void VerifyA3Gases(string reportPath)
        {
            Legacy.LegacyGasContentAuthoring.Migrate();
            GridSandboxVerification.VerifyA3GasContracts(reportPath);
            WeaponWorldMigrationTests.ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload();
            File.AppendAllText(reportPath, "PASS actual authored weapon outfit, ammunition transport, fort combat and reload reservation JSON restore.\n");
        }

        internal static void VerifyA1(string reportPath)
        {
            ScenarioLaunchSettingsAuthoring.Install();
            Legacy.LegacyBuiltinContentAuthoring.Migrate();
            LegacyAttachmentAuthoring.Migrate();
            Legacy.LegacyPresentationLabelsAuthoring.Migrate();
            Legacy.LegacyGasContentAuthoring.Migrate();
            using var report = new StreamWriter(reportPath) { AutoFlush = true };
            var failures = new List<string>();
            Check("partial combat formulas reject", () => OverfittingA1ContractTests.ArmedCatalogRejectsMissingCombatFormulasBeforePublishing(false));
            Check("absent combat formulas reject", () => OverfittingA1ContractTests.ArmedCatalogRejectsMissingCombatFormulasBeforePublishing(true));
            Check("optional siege art; requested missing feature rejects", OverfittingA1ContractTests.SurfaceArtAllowsUnusedSiegeFeaturesAndRejectsMissingRequestedFeature);
            Check("non-water resource site rate and terrain conservation", () => Run(test => test.ResourceSitePumpProducesNonWaterAtSiteRateWithoutWithdrawingTerrainWater()));
            foreach (string reason in new[] { "power", "full", "missing" })
                Check("non-water rejected output and recovery: " + reason, () => Run(test => test.NonWaterResourceSitePumpRejectionDoesNotAccumulateOutputOrConsumeTerrain(reason)));
            Check("finite terrain mismatch preserves stock", () => Run(test => test.TerrainPumpRejectsDifferentFluidKindAndPreservesFiniteSource()));
            Check("JSON facility/boundary project identity, continued construction and malformed kind rejection", OverfittingA1ContractTests.JsonRoundTripKeepsFacilityAndBoundaryProjectsDistinct);
            Check("explicit SO facility, attachment, label, construction and restore contracts", () =>
                GridSandboxVerification.VerifyA2PublicContracts(Path.Combine(Path.GetDirectoryName(reportPath), "a2-contracts.txt")));
            Check("actual outfitting, fort combat, reload reservation and JSON restore", WeaponWorldMigrationTests.ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload);
            NUnit.Framework.Assert.That(failures, NUnit.Framework.Is.Empty, string.Join("\n", failures));
            void Check(string label, Action action)
            {
                try { action(); report.WriteLine("PASS " + label); }
                catch (Exception error) { string failure = "FAIL " + label + " " + error; failures.Add(failure); report.WriteLine(failure); }
            }
            void Run(Action<FacilityNaturalResourceContractTests> action)
            {
                var test = new FacilityNaturalResourceContractTests();
                try { action(test); }
                finally { test.Cleanup(); }
            }
        }
    }
}
