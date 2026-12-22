using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyModularTraits()
        {
            RequireBatch();
            var checks = new List<string>();
            var failures = new List<string>();
            void Run(string name, Action action)
            {
                try
                {
                    action();
                    checks.Add("PASS " + name);
                }
                catch (Exception e)
                {
                    checks.Add("FAIL " + name + " :: " + e);
                    failures.Add(name + ": " + e.Message);
                }
            }

            try
            {
                int created = TraitModuleStarterAssetSetup.EnsureStarterAssets();
                checks.Add("INFO starter-assets-created=" + created);

                Run("ResidentTraitTests.TraitsChangeFutureNeedRatesForTheirOwnerAcrossReloadAndRemoval",
                    ResidentTraitTests.TraitsChangeFutureNeedRatesForTheirOwnerAcrossReloadAndRemoval);
                Run("ResidentTraitTests.TheCompiledDescriptionUsesTheSameNeedRateAsPlay",
                    ResidentTraitTests.TheCompiledDescriptionUsesTheSameNeedRateAsPlay);
                Run("ResidentTraitTests.RaidObjectivesAndTraitsShareOneDefinitionForEachTaskId",
                    ResidentTraitTests.RaidObjectivesAndTraitsShareOneDefinitionForEachTaskId);
                Run("ResidentTraitTests.OneStockedMealRelievesMoreHungerForTheResidentWithSmallAppetite",
                    ResidentTraitTests.OneStockedMealRelievesMoreHungerForTheResidentWithSmallAppetite);
                Run("ResidentTraitTests.PerformanceScaleTraitScalesRealPerformanceQueriesAndRejectsInvalidInputs",
                    ResidentTraitTests.PerformanceScaleTraitScalesRealPerformanceQueriesAndRejectsInvalidInputs);
                Run("ResidentTraitTests.MoodScaleTraitChangesBaseMoodDistressLossAndBreakdownChance",
                    ResidentTraitTests.MoodScaleTraitChangesBaseMoodDistressLossAndBreakdownChance);
                Run("ResidentTraitTests.PersonalityAxisBiasStacksClampsAndUpdatesOnTraitChange",
                    ResidentTraitTests.PersonalityAxisBiasStacksClampsAndUpdatesOnTraitChange);
                Run("ResidentTraitTests.TraitPresenceConditionCreatesStaticSynergyBetweenTraits",
                    ResidentTraitTests.TraitPresenceConditionCreatesStaticSynergyBetweenTraits);
                Run("ResidentTraitTests.LiveContextualConditionsRespondDynamicallyToHourEnvironmentAndRoom",
                    ResidentTraitTests.LiveContextualConditionsRespondDynamicallyToHourEnvironmentAndRoom);
                Run("ResidentTraitTests.TraitPowerValueAndExperienceRequirementCompileFromModularParts",
                    ResidentTraitTests.TraitPowerValueAndExperienceRequirementCompileFromModularParts);
                Run("StarterAssets.CompileInWorldCatalog", VerifyStarterAssetsCompileInWorldCatalog);
                Run("WorkPerformanceContractTests.Verify", WorkPerformanceContractTests.Verify);
            }
            finally
            {
                File.WriteAllLines(EvidencePath("modular-traits-contracts.txt"), checks);
            }

            if (failures.Count > 0)
                throw new Exception("Modular trait verification failed:\n" + string.Join("\n", failures));
        }

        private static void VerifyStarterAssetsCompileInWorldCatalog()
        {
            const string root = TraitModuleStarterAssetSetup.RootFolder + "/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"));
            ResidentRoutineSO routineSource;
            using (var catalogSo = new SerializedObject(catalog))
                routineSource = (ResidentRoutineSO)catalogSo.FindProperty("residentRoutine").objectReferenceValue;
            var routine = Object.Instantiate(routineSource);
            var testTrait = ScriptableObject.CreateInstance<ResidentTraitSO>();
            try
            {
                var nightCond = AssetDatabase.LoadAssetAtPath<ResidentTraitConditionSO>(root + "Conditions/Condition Night Hours 20-05.asset");
                var coldCond = AssetDatabase.LoadAssetAtPath<ResidentTraitConditionSO>(root + "Conditions/Condition Cold Below 10C.asset");
                var indoorCond = AssetDatabase.LoadAssetAtPath<ResidentTraitConditionSO>(root + "Conditions/Condition Indoor Room.asset");
                var constructFast = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Construction Fast x1.2.asset");
                var moodOpt = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Mood Optimist +0.08.asset");
                var steelNerves = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Mood Steel Nerves.asset");
                var biasBold = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Bias Bold +0.5.asset");

                Assert.That(nightCond, Is.Not.Null);
                Assert.That(coldCond, Is.Not.Null);
                Assert.That(indoorCond, Is.Not.Null);
                Assert.That(constructFast, Is.Not.Null);
                Assert.That(moodOpt, Is.Not.Null);
                Assert.That(steelNerves, Is.Not.Null);
                Assert.That(biasBold, Is.Not.Null);

                using (var so = new SerializedObject(testTrait))
                {
                    so.FindProperty("id").stringValue = "trait:starter-pack-smoke";
                    so.FindProperty("label").stringValue = "스타터 조합 테스트";
                    var effects = so.FindProperty("effects");
                    effects.arraySize = 3;
                    effects.GetArrayElementAtIndex(0).objectReferenceValue = moodOpt;
                    effects.GetArrayElementAtIndex(1).objectReferenceValue = steelNerves;
                    effects.GetArrayElementAtIndex(2).objectReferenceValue = biasBold;

                    var groups = so.FindProperty("conditionalEffects");
                    groups.arraySize = 2;
                    var g0 = groups.GetArrayElementAtIndex(0);
                    g0.FindPropertyRelative("condition").objectReferenceValue = nightCond;
                    g0.FindPropertyRelative("effects").arraySize = 1;
                    g0.FindPropertyRelative("effects").GetArrayElementAtIndex(0).objectReferenceValue = constructFast;

                    var g1 = groups.GetArrayElementAtIndex(1);
                    g1.FindPropertyRelative("condition").objectReferenceValue = coldCond;
                    g1.FindPropertyRelative("effects").arraySize = 1;
                    g1.FindPropertyRelative("effects").GetArrayElementAtIndex(0).objectReferenceValue = constructFast;

                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                var rareCombat = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Rare Combat Veteran x1.35.asset");
                var rareChef = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Rare Master Chef x1.35.asset");
                var rareHost = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(root + "Effects/Effect Rare Star Host x1.35.asset");
                Assert.That(rareCombat, Is.Not.Null);
                Assert.That(rareChef, Is.Not.Null);
                Assert.That(rareHost, Is.Not.Null);
                Assert.That(rareCombat.PowerValue, Is.EqualTo(1.25).Within(1e-5));
                Assert.That(rareChef.PowerValue, Is.EqualTo(1.15).Within(1e-5));

                using (var so = new SerializedObject(routine))
                {
                    // This fixture measures traits it grants explicitly against a neutral subject.
                    so.FindProperty("startingTraitGroups").ClearArray();
                    var traits = so.FindProperty("traits");
                    var existing = new HashSet<Object>();
                    for (int i = 0; i < traits.arraySize; i++) existing.Add(traits.GetArrayElementAtIndex(i).objectReferenceValue);
                    foreach (string guid in AssetDatabase.FindAssets("t:ResidentTraitSO", new[] { root + "Traits" }))
                    {
                        var starter = AssetDatabase.LoadAssetAtPath<ResidentTraitSO>(AssetDatabase.GUIDToAssetPath(guid));
                        if (starter && existing.Add(starter))
                        {
                            int idx = traits.arraySize++;
                            traits.GetArrayElementAtIndex(idx).objectReferenceValue = starter;
                        }
                    }
                    int index = traits.arraySize;
                    traits.arraySize = index + 1;
                    traits.GetArrayElementAtIndex(index).objectReferenceValue = testTrait;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                using (var so = new SerializedObject(catalog))
                {
                    so.FindProperty("residentRoutine").objectReferenceValue = routine;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                var world = catalog.CreateWorld(8, 4, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(),
                        Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Assert.That(world.Construction.Workforce.TryAdd("starter-subject", new CellCoord(1, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll("starter-subject"), Is.True);
                int changesBefore = world.Residents.GetRecentActivity("starter-subject").Where(e => e.KindId=="journal:trait-change").Sum(e => e.Count);
                Assert.That(world.Residents.TryGainTrait("starter-subject", "trait:starter-pack-smoke"), Is.True);
                Assert.That(world.Residents.ReadPersonalityAxis("starter-subject", "axis:bold"), Is.EqualTo(.5).Within(1e-6));
                world.Tick(.5, new EnvironmentStepInputs(20, 70));
                Assert.That(world.Residents.TraitCatalog.Count(t => t.Id.StartsWith("trait:modular:", StringComparison.Ordinal)), Is.EqualTo(14));
                Assert.That(world.Residents.TryRead("starter-subject", out var before), Is.True);
                Assert.That(world.Residents.TryGainTrait("starter-subject", "trait:modular:optimist"), Is.True);
                Assert.That(world.Residents.TryRead("starter-subject", out var after), Is.True);
                Assert.That(after.Mood-before.Mood, Is.EqualTo(.08).Within(1e-6));
                Assert.That(world.Residents.ReadPersonalityAxis("starter-subject", "axis:optimistic"), Is.EqualTo(.5).Within(1e-6));
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
                Assert.That(restored.Residents.GetTraits("starter-subject").Any(t => t.Id=="trait:modular:optimist"), Is.True);
                Assert.That(restored.Residents.GetRecentActivity("starter-subject").Where(e => e.KindId=="journal:trait-change").Sum(e => e.Count), Is.EqualTo(changesBefore+2));
                Assert.That(restored.Residents.TryLoseTrait("starter-subject", "trait:modular:optimist"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(testTrait);
                Object.DestroyImmediate(routine);
                Object.DestroyImmediate(catalog);
            }
        }
    }
}
