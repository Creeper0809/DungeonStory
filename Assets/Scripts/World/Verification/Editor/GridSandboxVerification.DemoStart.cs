using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string DemoProofKey = "DungeonStory.DemoStartProof";
        private static IEnumerator demoProof;
        private static string demoError;

        public static void VerifyResidentAptitudes()
        {
            RequireBatch();
            CharacterOriginContractTests.SameOriginPreservesCreationValuesAndCheckpoint();
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            var draft = scenario.CreateDraft(1241);
            Assert.That(draft.TryChooseSettlement(draft.Region.Home, out var reason), Is.True, reason);
            var world = scenario.CreateWorld(draft, out _);
            CharacterOriginContractTests.AgeScalesNewPracticeAndPreservesInitialExperience();
            CharacterOriginContractTests.StartingConditionsAndProsthesisSurviveReload();
            NewGameDraftContractTests.StartingHealthUsesStoryRiskAndExcludesIncompatibleConditions();
            CharacterOriginContractTests.CheckStartingTraitRolls(world);
            var initial = draft.Residents.ToArray();
            Assert.That(initial.Select(person => person.DisplayName), Is.Unique);
            for (int i = 0; i < initial.Length; i++)
                Assert.That(world.CharacterDisplayName(initial[i].Name), Is.EqualTo(initial[i].DisplayName));
            Assert.That(draft.TryLock(0, true), Is.True);
            Assert.That(draft.TryReroll(0), Is.False);
            Assert.That(draft.RerollUnlocked(), Is.EqualTo(draft.Residents.Count - 1));
            Assert.That(draft.Residents[0].Origin, Is.SameAs(initial[0].Origin));
            Assert.That(draft.Residents.Select(person => person.DisplayName), Is.Unique);
            for (int i = 1; i < initial.Length; i++)
            {
                Assert.That(draft.Residents[i].Name, Is.EqualTo(initial[i].Name));
                Assert.That(draft.Residents[i].DisplayName, Is.Not.EqualTo(initial[i].DisplayName));
                Assert.That(draft.Residents[i].Origin.StartingBackground, Is.Not.EqualTo(initial[i].Origin.StartingBackground));
            }
            var rerolled = scenario.CreateWorld(draft, out _);
            var locked = draft.Residents[0].Name;
            var save = GridWorldPersistence.CaptureForSceneReload(rerolled);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, rerolled, out var loaded, out var error), Is.True, error);
            foreach (string skill in new[] { "proficiency:ranged-combat", "proficiency:fieldwork" })
            {
                var range = draft.Skills.Single(entry => entry.Id == skill);
                Assert.That(range.Maximum, Is.GreaterThan(range.Minimum), skill);
                var levels = new System.Collections.Generic.HashSet<int>();
                foreach (var resident in draft.Residents)
                {
                    var xp = resident.Origin.Proficiencies.Single(entry => entry.SkillId == skill).Experience;
                    Assert.That(xp, Is.InRange((double)range.Minimum, (double)range.Maximum), skill);
                    Assert.That(world.TryReadProficiency(resident.Name, skill, out var original), Is.True);
                    Assert.That(rerolled.TryReadProficiency(resident.Name, skill, out var current), Is.True);
                    Assert.That(loaded.TryReadProficiency(resident.Name, skill, out var restored), Is.True);
                    if (resident.Name == locked) Assert.That(xp, Is.EqualTo(original), skill);
                    Assert.That(current, Is.EqualTo(xp), skill);
                    Assert.That(restored, Is.EqualTo(xp), skill);
                    levels.Add(new ProficiencyProgress(original).Level);
                    levels.Add(new ProficiencyProgress(current).Level);
                    Debug.Log($"DEMO_SKILL {resident.Name} {skill} initial={original} reroll={current} restored={restored}");
                }
                Assert.That(levels.Count, Is.GreaterThan(1), skill);
            }
            Assert.That(rerolled.Residents.GetTraits(locked).Select(t => t.Id),
                Is.EqualTo(world.Residents.GetTraits(locked).Select(t => t.Id)));
            foreach (var candidate in draft.Residents.Skip(1))
            {
                var traits = rerolled.Residents.GetTraits(candidate.Name);
                Assert.That(traits.Count(t => t.PersonalityAxes.Count > 0), Is.InRange(1, 2));
                Assert.That(traits.Count(t => t.PersonalityAxes.Count == 0), Is.InRange(1, 3));
            }
            foreach (var resident in draft.Residents)
            {
                var origin = resident.Origin;
                var cost = resident.Allocation;
                Assert.That(cost.SkillCost, Is.EqualTo(origin.Proficiencies.Sum(p => draft.Budget.SkillCost((int)p.Experience))));
                Assert.That(cost.SkillCost + cost.TraitCost + cost.AptitudeCost, Is.LessThanOrEqualTo(cost.Budget));
                Assert.That(loaded.CharacterDisplayName(resident.Name), Is.EqualTo(resident.DisplayName));
                Assert.That(loaded.Residents.ReadStartingBackground(resident.Name), Is.EqualTo(origin.StartingBackground));
                Assert.That(loaded.Bodies.TryReadAge(resident.Name, out var age), Is.True);
                Assert.That(age.Years, Is.EqualTo(origin.StartingAge.Value).Within(.00001));
                int disease = 0;
                foreach (var condition in origin.StartingHealth)
                {
                    if (condition.IsImplant)
                    {
                        Assert.That(loaded.Bodies.TryReadPart(resident.Name, condition.Slot, out var part), Is.True);
                        Assert.That(part.ImplantId, Is.EqualTo(condition.Id));
                        continue;
                    }
                    Assert.That(loaded.Bodies.TryReadIllness(resident.Name, disease++, out var illness) && illness.Active, Is.True);
                    Assert.That(illness.Id, Is.EqualTo(condition.Id));
                    Assert.That(illness.SourceSlot, Is.EqualTo(condition.Slot));
                }
                Assert.That(loaded.Bodies.GetIllnessCount(resident.Name), Is.EqualTo(disease));
                Assert.That(cost.Features, Is.EquivalentTo(loaded.Residents.GetTraits(resident.Name).Select(t => t.Id)
                    .Concat(loaded.Residents.ReadAptitudes(resident.Name).Select(a => a.SkillId))));
                foreach (var aptitude in loaded.Residents.ReadAptitudes(resident.Name))
                {
                    Assert.That(loaded.TryReadProficiency(resident.Name, aptitude.SkillId, out var trainedXp), Is.True);
                    Assert.That(trainedXp, Is.EqualTo(origin.Proficiencies.Single(p => p.SkillId == aptitude.SkillId).Experience));
                    Assert.That(new ProficiencyProgress(trainedXp).Level, Is.AtLeast(5), aptitude.Label);
                }
                Assert.That(loaded.Bodies.TryReadSex(resident.Name, out var sex), Is.True);
                Assert.That(sex, Is.EqualTo(world.Bodies.PreviewStartingSex(resident.Name, origin.Seed)));
            }
            var sample = draft.StageReroll();
            Assert.That(sample.TryReroll(0), Is.False);
            var originalCandidate = draft.Residents[1];
            var seenNames = new System.Collections.Generic.HashSet<string>();
            var seenStories = new System.Collections.Generic.HashSet<string>();
            var eligible = scenario.BackgroundChoices.ToDictionary(story => story.id,
                story => scenario.StartingStory(story.id).PreferredWork.ToArray().Select(skill => skill.Id).ToArray());
            var startingRules = world.Residents.StartingRules();
            foreach (var resident in draft.Residents)
            {
                var key = resident.Origin.StartingBackground;
                Assert.That(eligible[key], Does.Contain(loaded.Residents.ReadAptitudes(resident.Name).First().SkillId), key);
                Assert.That(scenario.StartingStory(resident.Name).title, Is.Not.Null.And.Not.Empty, "Legacy story key");
            }
            Assert.That(sample.TryReroll(1, _ => false), Is.False);
            Assert.That(sample.Residents[1], Is.SameAs(originalCandidate));
            int young = 0, older = 0, youngIll = 0, olderIll = 0, peak = 0;
            int multipleHealth = 0, youngMulti = 0, olderMulti = 0, most = 0;
            var conditions = new System.Collections.Generic.HashSet<string>();
            int trained = 0, untrained = 0, trainedLevels = 0, untrainedLevels = 0, lowestTrained = int.MaxValue;
            int multiple = 0;
            for (int i = 0; i < 2000; i++)
            {
                var outgoing = sample.Residents[1];
                Assert.That(sample.TryReroll(1), Is.True);
                var pick = sample.Residents[1];
                Assert.That(pick.DisplayName, Is.Not.EqualTo(outgoing.DisplayName));
                Assert.That(pick.Origin.StartingBackground, Is.Not.EqualTo(outgoing.Origin.StartingBackground));
                Assert.That(sample.Residents.Select(person => person.DisplayName), Is.Unique);
                seenNames.Add(pick.DisplayName);
                var story = pick.Origin.StartingBackground;
                seenStories.Add(story);
                var aptitudes = startingRules.Draw(pick.Name, pick.Origin.Seed, story).aptitudes;
                Assert.That(eligible[story], Does.Contain(aptitudes.First().SkillId), story);
                Assert.That(pick.Allocation.Features, Is.SupersetOf(aptitudes.Select(a => a.SkillId)), story);
                int sampledAge = (int)pick.Origin.StartingAge.Value;
                var health = pick.Origin.StartingHealth;
                bool sick = health.Count > 0;
                foreach (var state in health) conditions.Add(state.Id);
                if (health.Count > 1)
                {
                    multipleHealth++;
                    most = Math.Max(most, health.Count);
                    if (sampledAge <= 25) youngMulti++;
                    if (sampledAge >= 65) olderMulti++;
                    Assert.That(health.Select(c => c.Id), Is.Unique);
                    Assert.That(health.Where(c => c.Slot != null).Select(c => c.Slot), Is.Unique);
                }
                if (sampledAge <= 25) { young++; if (sick) youngIll++; }
                if (sampledAge >= 65) { older++; if (sick) olderIll++; }
                var points = pick.Allocation;
                int aptitudeCount = 0;
                foreach (var skill in pick.Origin.Proficiencies)
                {
                    int level = new ProficiencyProgress(skill.Experience).Level;
                    if (points.Features.Contains(skill.SkillId))
                    {
                        aptitudeCount++;
                        trained++;
                        trainedLevels += level;
                        lowestTrained = Math.Min(lowestTrained, level);
                        Assert.That(level, Is.AtLeast(5), skill.SkillId);
                    }
                    else
                    {
                        untrained++;
                        untrainedLevels += level;
                    }
                }
                if (aptitudeCount > 1) multiple++;
                var spent = pick.Origin.Proficiencies.Sum(p => sample.Budget.SkillCost((int)p.Experience)) +
                    points.TraitCost + points.AptitudeCost;
                Assert.That(points.Budget, Is.EqualTo(sample.Budget.AtAge(sampledAge, !sick).points));
                Assert.That(spent, Is.LessThanOrEqualTo(points.Budget));
                peak = Math.Max(peak, pick.Origin.Proficiencies.Count(p => new ProficiencyProgress(p.Experience).Level >= 9));
            }
            Assert.That(draft.Residents[1], Is.SameAs(originalCandidate));
            Assert.That(seenStories, Is.EquivalentTo(scenario.BackgroundChoices.Select(story => story.id)));
            Assert.That(seenNames.Count, Is.GreaterThan(1));
            Assert.That(eligible.Values.SelectMany(ids => ids).Distinct(),
                Is.EquivalentTo(startingRules.Aptitudes.Select(option => option.SkillId)));
            Debug.Log($"ROSTER_NAMES rerolls=2000 names={seenNames.Count} stories={seenStories.Count} preserved={draft.Residents[0].DisplayName}");
            Assert.That(multiple, Is.Positive);
            Assert.That(untrained, Is.Positive);
            Debug.Log($"APTITUDE_START trained={trained} min={lowestTrained} average={(double)trainedLevels / trained:F2} " +
                $"others={(double)untrainedLevels / untrained:F2} multiple={multiple}");
            Assert.That(conditions, Is.EquivalentTo(scenario.IllnessChoices.Select(choice => choice.id)));
            Assert.That(multipleHealth, Is.Positive);
            Assert.That(olderMulti * young, Is.GreaterThan(youngMulti * older));
            Debug.Log($"ROSTER_HEALTH multiple={multipleHealth} max={most} youngMulti={youngMulti}/{young} elderMulti={olderMulti}/{older}");
            Debug.Log($"RESIDENT_DRAFT sampled=2000 youngIll={youngIll}/{young} elderIll={olderIll}/{older} distinct={conditions.Count} peakLv9={peak}");
            WorkPerformanceContractTests.Verify();
            ConstructionAccessTests.AuthoredExtractionUsesTheWorkersSpeed("wood", "performance:work:logging:speed");
            ConstructionAccessTests.AuthoredExtractionUsesTheWorkersSpeed("stone", "performance:work:quarry:speed");
            ConstructionAccessTests.GathererPerformanceSurvivesHandoffAndReload();
            CharacterOriginContractTests.CheckDemoAptitudes(world);
            EquipmentWorldTests.CarriedGear_UsesCatalogMassOnceWhetherWornOrStored();
            FamilyPlanningTests.SexSpecificReproductiveOrgansGateConceptionAcrossReload();
            Debug.Log("PASS fertility, gestation injury and loss, grief and family reload");
            EquipmentWorldTests.PairedEars_HearingAndMountsFollowEachSurvivingSide();
            EquipmentWorldTests.EarGuard_OnlyShieldsWornEar();
            EquipmentWorldTests.LosingEars_DoesNotRedirectHitsOutsideTheHead();
            MedicalOperationTests.ArtificialEar_RestoresHearingOnTheOperatedSide();
            Debug.Log("PASS independent ears, hearing, equipment, alert range, surgery and reload");
            EquipmentWorldTests.SpeciesAnatomy_TailArmorOnlyProtectsAnExistingTail();
            EquipmentWorldTests.TailGuard_CancelAndRetryRecordsOnlyTheCompletedEquip();
            Debug.Log("PASS species anatomy, tail guard coverage, refusal, severance and recovery from save");
            IndividualProductionContractTests.StaffedRecipeCreditsOnlyAcceptedWork();
            IndividualProductionContractTests.UnstaffedAndUnlinkedRecipesKeepTheirRate();
            var weapons = new WeaponUseMigrationTests();
            weapons.MeleePracticeShortensFirstAndRepeatIntervalsAndCreditsOnlyReleasedAttacks();
            weapons.Reload_RespectsOtherReservation_CancelDoesNotConsume();
            weapons.NoAmmo_DoesNotFire_AndReportsOnlyOneUnavailability();
            weapons.RepeatingBurst_UsesAuthoredRoundsAndDamage_AndCapsConsumptionAtRemainingMagazine(2, .25, 12.5);
            File.WriteAllText(EvidencePath("resident-aptitudes.txt"),
                "PASS origin, ranged combat and fieldwork levels, starting personalities and traits, locked reroll, weighted skills, gathering, experience, mood, fatigue, restore, invalid saves, production and attacks.\n");
        }

        public static void VerifyDemoStartContracts()
        {
            RequireBatch();
            SettlementSelectionContractTests.Verify();
            CharacterOriginContractTests.SameOriginPreservesCreationValuesAndCheckpoint();
            CharacterOriginContractTests.UnknownSkillRejectsBeforeCreatingActorOrWorker();
            CharacterOriginContractTests.OriginOwnsItsInputAndRejectsInvalidEntries();
            CharacterOriginContractTests.ProficiencyLevelsFollowPracticeMilestones();
            NewGameDraftContractTests.Verify();
            EditorSceneManager.OpenScene("Assets/Scenes/GridSandbox.unity");
            DemoSceneAuthoring.CreateAssets();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            File.WriteAllText(EvidencePath("demo-contracts.txt"), "PASS settlement validation, selected-home checkpoint, seeded character creation, locked rerolls and command rejection.\n");
        }

        public static void RequestDemoStartPlay()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PREPARED_BUFFET") == "1")
            { RequestPreparedBuffet(); return; }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_COOKING_FACILITIES") == "1")
            {
                RequestCookingFacilities();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CURRENT_SPECIES") == "1")
            {
                RequestCurrentSpeciesArtwork();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DOUBLE_BED_ART") == "1")
            {
                VerifyDoubleBedArtwork();
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") != null)
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") == "review")
                {
                    PlumbedHygieneAuthoring.RepairServiceContracts();
                    HygieneContentAuthoring.RepairContacts();
                    Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
                    VerifyOverfittingContracts(EvidencePath("hygiene-review-contracts.txt"), new[] {
                        typeof(PlumbedHygieneContractTests), typeof(FoodExposureContractTests),
                        typeof(ReviewEquipmentPossessionTests), typeof(FacilityAuditRegressionTests),
                        typeof(HygieneRegressionContractTests), typeof(HygieneWorldContractTests),
                        typeof(MedicalRequestContractTests), typeof(ResidentFacilityNeedTests),
                        typeof(FacilityServiceEligibilityTests), typeof(ResidentBreakdownEpisodeTests),
                        typeof(EquipmentPolicyContractTests), typeof(EquipmentSalesContractTests),
                        typeof(ItemMaintenanceContractTests), typeof(JourneyCareContractTests)
                    });
                    EditorApplication.Exit(0); return;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") != "play")
                    PlumbedHygieneAuthoring.Install();
                Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
                string plumbingMode=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE");
                if(plumbingMode!="play")
                    VerifyOverfittingContracts(EvidencePath("plumbed-hygiene-contracts.txt"), (plumbingMode=="all" || plumbingMode=="verifyall")
                        ? new[] { typeof(PlumbedHygieneContractTests),typeof(HygieneWorldContractTests),typeof(MedicalRequestContractTests),typeof(ResidentFacilityNeedTests),typeof(FacilityServiceEligibilityTests) }
                        : new[] { typeof(PlumbedHygieneContractTests) });
                if(plumbingMode=="contracts" || plumbingMode=="all") { EditorApplication.Exit(0); return; }

            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != null)
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_COMPACT_HYGIENE") == "art")
                    CompactHygieneAuthoring.Apply();
                else
                {
                    UnifiedUnderwearAuthoring.Install();
                    HygieneContentAuthoring.Install();
                    EquipmentCareContentAuthoring.Install();
                }
                Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
                var hygieneChecks = new[] {
                    typeof(EquipmentPolicyContractTests), typeof(ItemMaintenanceContractTests), typeof(FoodExposureContractTests),
                    typeof(HygieneWorldContractTests), typeof(ItemServiceWorldContractTests), typeof(EquipmentSalesContractTests), typeof(EquipmentComfortContractTests), typeof(DraftedEquipmentWorldContractTests), typeof(AutomaticProductionWorldTests), typeof(EquipmentWalkingWorldContractTests), typeof(MedicalRequestContractTests) };
                string selectedChecks = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT_CHECKS");
                if (!string.IsNullOrEmpty(selectedChecks))
                {
                    var names = selectedChecks.Split(',');
                    hygieneChecks = hygieneChecks.Where(check => names.Contains(check.Name)).ToArray();
                    Assert.That(hygieneChecks.Length, Is.EqualTo(names.Length), "Unknown hygiene/equipment contract fixture.");
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != "play")
                    VerifyOverfittingContracts(EvidencePath("hygiene-equipment-contracts.txt"), hygieneChecks);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") == "contracts")
                { EditorApplication.Exit(0); return; }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") != null)
            {
                // Verification consumes the current authored Demo assets without rewriting them.
                VerifyOverfittingContracts(EvidencePath("core-research-contracts.txt"), new[] {
                    typeof(CoreResearchProgressionContractTests), typeof(ResearchContractTests), typeof(MultiResearchMaterialsContractTests), typeof(ResearchUnlockGrantContractTests) });
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") == "contracts")
                { EditorApplication.Exit(0); return; }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FRAME_GAS_CONTRACTS") == "1")
            {
                VerifyOverfittingContracts(EvidencePath("frame-gas-contracts.txt"), new[] {
                    typeof(BoundedNavigationRoutesTests), typeof(CargoBreakdownRecoveryTests),
                    typeof(NavigationRoutesTests), typeof(ResidentBreakdownEpisodeTests),
                    typeof(DiningBreakdownPickupTests), typeof(DeferredBreakdownSelectionTests)
                });
                FrameRegressionVisualVerification.RunSliced(EvidencePath("sliced-sky-contracts.txt"));
                FrameRegressionVisualVerification.RunItemBuffers(EvidencePath("item-buffer-contracts.txt"));
                EditorApplication.Exit(0);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLUID_RECIPES") == "1")
                VerifyFluidRecipeContracts(EvidencePath("fluid-recipe-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PAID_INFORMATION") == "1")
                VerifyPaidInformationContracts(EvidencePath("paid-information-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEFINITION_ASSEMBLY") == "1")
                VerifyDefinitionAssemblyContracts(EvidencePath("definition-assembly-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_MAINTENANCE") == "1")
                VerifyBoundaryMaintenanceContracts(EvidencePath("boundary-maintenance-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_PROFILES") == "1")
                VerifyBoundaryProfileContracts(EvidencePath("boundary-profile-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_WEAPONS") == "1")
                VerifyMultiWeaponContracts(EvidencePath("multi-weapon-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGISTERED_WORK") == "1")
                VerifyRegisteredWorkContracts(EvidencePath("registered-work-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_FOLLOWUPS") == "1")
                VerifyBreakdownFollowupContracts(EvidencePath("breakdown-followup-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SERVICE_DOORS") == "1")
                VerifyServiceDoorContracts(EvidencePath("service-door-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEAPON_PARAMETERS") == "1")
                VerifyWeaponParameterContracts(EvidencePath("weapon-parameter-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_CARAVANS") == "1")
                VerifyMultiCaravanContracts(EvidencePath("multi-caravan-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DISPATCH_PORTS") == "1")
                VerifyDispatchPortContracts(EvidencePath("dispatch-port-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEGACY_AUTHORING") == "1")
                LegacyAuthoringLayoutVerification.Verify(EvidencePath("legacy-authoring-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ATLAS_IMPORTERS") == "1")
                PixelAtlasImportVerification.Verify(EvidencePath("atlas-import-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ASSEMBLY_BOUNDARY") == "1")
                OverfittingAssemblyVerification.Verify(EvidencePath("assembly-boundaries.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRE_ITEMS") == "1")
                OverfittingRemediationVerification.VerifyFireWorkItems(EvidencePath("fire-item-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESEARCH_MATERIALS") == "1")
                OverfittingRemediationVerification.VerifyResearchMaterials(EvidencePath("research-material-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_LIQUIDS") == "1")
                OverfittingRemediationVerification.VerifyMultiLiquids(EvidencePath("multi-liquid-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VISUAL_METADATA") == "1")
                OverfittingRemediationVerification.VerifyVisualMetadata(EvidencePath("visual-metadata-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CUSTOM_ACTIVITIES") == "1")
                OverfittingRemediationVerification.VerifyCustomActivities(EvidencePath("custom-activity-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SPECIES_SEX") == "1")
                OverfittingRemediationVerification.VerifySpeciesSex(EvidencePath("species-sex-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SITES") == "1")
                OverfittingRemediationVerification.VerifyWorldSites(EvidencePath("world-site-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGIONAL_WORLD") == "1")
                OverfittingRemediationVerification.VerifyRegionalWorld(EvidencePath("regional-world-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPEDITION_DEFEAT") == "1")
                OverfittingRemediationVerification.VerifyExpeditionDefeat(EvidencePath("expedition-defeat-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GATES") == "1")
                OverfittingRemediationVerification.VerifyA3Gates(EvidencePath("a3-gate-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_OBJECTIVES") == "1")
                OverfittingRemediationVerification.VerifyA3Objectives(EvidencePath("a3-objective-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GENERATION") == "1")
                OverfittingRemediationVerification.VerifyA3Generation(EvidencePath("a3-generation-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_SPECIES") == "1")
                OverfittingRemediationVerification.VerifyA3Species(EvidencePath("a3-species-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GAS") == "1")
                OverfittingRemediationVerification.VerifyA3Gases(EvidencePath("a3-gas-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_A1") == "1")
                OverfittingRemediationVerification.VerifyA1(EvidencePath("a1-contracts.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_REFACTOR") == "1")
                BoundaryRefactorVerification.Verify(EvidencePath("boundary-refactor.txt"));
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FACILITY_GRID") == "1")
                FacilityGridAuthoring.Apply();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRST_HOSPITALITY") == "1")
            {
                EnsureBoundaryConstructionContent();
                EnsureStarterWeaponContent();
                CultivationContentAuthoring.ExtendDefaultHarvestWindow();
                CultivationContentAuthoring.BalanceGrainMealIngredients();
                CultivationContentAuthoring.BalanceDefaultSummerExposure();
                var summerCrops = new CultivationContractTests();
                summerCrops.AuthoredSunGrainSurvivesWateredSummerDayAndNightButDiesInExtremeHeat(false);
                summerCrops.AuthoredSunGrainSurvivesWateredSummerDayAndNightButDiesInExtremeHeat(true);
                File.WriteAllText(EvidencePath("summer-crop-contracts.txt"), "PASS actual authored grain survives 600-second summer day/night after one watering; extreme heat still kills without harvest output.\n");
                DungeonStoneStartAuthoring.SetSixDayStartingRations();
                FirstRaidContentAuthoring.RequireReadinessForDemoFirstRaid();
                ImmersionContentAuthoring.FinishDemoFloodRefugeAtSafeGround();
                WorldDefenseAssetSetup.RepairScoutSwimmingContent();
                RecedingWaterTraversalTests.Verify();
                var traversalContracts = new TacticalControlTests();
                traversalContracts.RetargetingMidStridePreservesPhysicalProgressAndWaitsForRealArrival(false);
                traversalContracts.RetargetingMidStridePreservesPhysicalProgressAndWaitsForRealArrival(true);
                traversalContracts.CancelledStrideCannotCrossANewWallAndResumesAfterTheRealEdgeReopens();
                File.WriteAllText(EvidencePath("receding-move-contracts.txt"), "PASS receding surface replans the same directed goal; blocked goal fails; valid cancelled strides and restore retain physical progress.\n");
                WorldEntranceContractTests.Verify();
                RaidObjectiveContractTests.BlockedScheduledEntryKeepsItsPlaceAndDoesNotRetargetARebuiltCore();
                File.WriteAllText(EvidencePath("raid-entrance-contracts.txt"), "PASS valid arrival with blocked interior target, blocked exterior rejection, save/restore and route reopening.\n");
                FacilityWaterPlacementContractTests.Verify();
                GroundHaulRoutingContractTests.RunDirectGroundDeliveryContracts();
                File.WriteAllText(EvidencePath("food-water-contracts.txt"), "PASS direct ground delivery/reservation/cancellation/restore and water placement permissions.\n");
                var travellerContracts = new CustomerExperienceContractTests();
                travellerContracts.TravellerOfferPrecedesIdentityTransferAndDuplicateAdmissionIsRejected();
                travellerContracts.TravellerWithoutOfferOrWithRejectedTransferDoesNotCreateAVisit();
                FirstRaidContractTests.Verify();
                ResidentEvacuationTests.VerifyFloodRefugeTermination();
                File.WriteAllText(EvidencePath("flood-refuge-contracts.txt"), "PASS authored refuge completion, persistent origin water, movement checkpoint and normal activity resumption.\n");
                File.WriteAllText(EvidencePath("traveller-first-raid-contracts.txt"), "PASS traveller offer/identity ordering, rejection/retry/duplicate admission and first raid state contracts.\n");
                RaisedProductionApproachTests.Verify();
                BoundaryWorkAreaTests.VerifyHorizontalConstructionClearance();
                File.WriteAllText(EvidencePath("safe-boundary-work-contracts.txt"), "PASS height 2/3 construction clearance, torso intersection rejection, side-wall rejection and candidate/arrival agreement.\n");
                File.WriteAllText(EvidencePath("raised-production-contracts.txt"), "PASS raised workshop actual resident production and input/output conservation; excessive height and blocking wall reject without consumption.\n");
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_FIRST_HOSPITALITY_REUSE_CONTRACTS") != "1")
                {
                FirstRaidContractTests.Verify();
                RoomEnclosureTests.Verify();
                new ResidentBreakdownEpisodeTests().SettlementQueriesUseAuthoredMealAndSleepingActivities();
                BoundaryConstructionTests.Verify();
                MultiCellWorkAreaTests.Verify();
                RaisedBuffetApproachTests.Verify();
                NaturalWaterCollectionTests.VerifyWadingBanks();
                EvacuationDiningTests.Verify();
                NaturalHarvestReachTests.Verify();
                RecedingWaterTraversalTests.Verify();
                BoundaryWorkAreaTests.VerticalFaceAcceptsBothSidesWithinBodyHeightAndRejectsDistantStands();
                BoundaryWorkAreaTests.HorizontalFaceAcceptsReachToRoofAndStandingAboveIt();
                BoundaryWorkAreaTests.InterveningBoundaryRejectsWorkDespiteFaceBeingWithinReach(BoundaryKind.Floor);
                BoundaryWorkAreaTests.InterveningBoundaryRejectsWorkDespiteFaceBeingWithinReach(BoundaryKind.Roof);
                BoundaryWorkAreaTests.WallBetweenDistantStandAndFaceDoesNotGrantReachAndAirNeedsSupport();
                BoundaryWorkAreaTests.CandidateEnumerationAndArrivalUseSameRule(BoundaryAxis.Vertical, 6);
                BoundaryWorkAreaTests.CandidateEnumerationAndArrivalUseSameRule(BoundaryAxis.Horizontal, 4);
                BoundaryWorkAreaTests.RestrictedAndExcludedStandsPreserveBoundaryReachChecks();
                BoundaryWorkAreaTests.DefaultAndCellWorkAreasKeepExistingCandidates();
                File.WriteAllText(EvidencePath("boundary-contracts.txt"), "PASS boundary delivery/work/cancel, boundary/body-height reach, multi-cell construction and restock/pickup conservation, natural harvest/ground pickup and receding-water traversal contracts.\n");
                }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_PATH") == "1")
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.MovementPathQueryCopiesOnlyRemainingStepsWithoutChangingMovement();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MAP_SIZE") == "1")
            {
                DungeonStory.Tests.WorldContracts.NewGameDraftContractTests.MapSizeSurvivesSelectionAndRerollWithoutChangingDefaults();
                File.WriteAllLines(EvidencePath("map-size-contracts.txt"), GenerationSelectionVerification.VerifyMapSizeOptions());
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CENTERED_LANDSCAPE") == "1")
            {
                DungeonStoneStartAuthoring.Install();
                var land = new DungeonStory.World.Contracts.Tests.TerrainStartLandContractTests();
                foreach (int width in new[] { 128, 192 })
                    foreach (int seed in new[] { 61429, 73911 })
                        land.DryLandMargin_ReservesConnectedBuildingGroundAndNearbyWater(seed, width);
                land.DryLandMargin_RejectsInsufficientLandAndLakeSpace();
                File.WriteAllText(EvidencePath("starter-land-contracts.txt"), "PASS flat supported starting land, nearby water, one-cell shore approaches, deterministic generation and insufficient-space rejection.\n");
                var tests = new DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests();
                tests.CenteredStart_GeneratesBothSidesAndPreservesDryFootprint(61429, 128);
                tests.CenteredStart_GeneratesBothSidesAndPreservesDryFootprint(73911, 192);
                tests.StartingFootprint_PreservesAuthoredAreaAndSupport(CellArea.Interior);
                tests.StartingFootprint_PreservesAuthoredAreaAndSupport(CellArea.Exterior);
                tests.ZeroResourceCounts_KeepTerrainWithoutAddingSitesOrWater();
                File.WriteAllText(EvidencePath("center-contracts.txt"), "PASS central start on two seeds/dimensions, both-side water/ore, dry support, walkable approaches, repeatability, indoor/outdoor and zero resources.\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STONE_START") == "1")
            {
                DungeonStoneStartAuthoring.Install();
                var contracts = new DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests();
                contracts.StartingFootprint_PreservesAuthoredAreaAndSupport(CellArea.Exterior);
                contracts.StartingFootprint_PreservesAuthoredAreaAndSupport(CellArea.Interior);
                File.WriteAllText(EvidencePath("start-area-contracts.txt"), "PASS outdoor/indoor start area, supporting ground, legacy default and blocked-area rejection.\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER") is "1" or "frequency") { GroundwaterGenerationAuthoring.Install(); VerifyGroundwaterContracts(); }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TORCH_VFX")=="1")TorchVfxAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLOPED_STAIRS") == "1")
            {
                SlopedStairAuthoring.Install();
                new DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests()
                    .LightingVisibilityShowsOnlyExposedSolidFaceAndKeepsRockAndDarkSpaceBehindUnknown();
                DungeonStory.Tests.WorldContracts.SlopedStairTests.ConnectedSlopesWalkBothWaysWithoutJumpAndRestore(1);
                DungeonStory.Tests.WorldContracts.SlopedStairTests.ConnectedSlopesWalkBothWaysWithoutJumpAndRestore(-1);
                DungeonStory.Tests.WorldContracts.SlopedStairTests.SlopeRejectsLongLinksAndReplacesNaturalHop();
                DungeonStory.Tests.WorldContracts.SlopedStairTests.ActorWalkingCostControlsPathPruning(7,15);
                DungeonStory.Tests.WorldContracts.SlopedStairTests.ActorWalkingCostControlsPathPruning(50,100);
                DungeonStory.Tests.WorldContracts.SlopedStairTests.ActorWalkingCostControlsPathPruning(200,400);
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.StairShaftOpensOnlyItsFloorAndRejectsIntermediateObstructions();
                File.WriteAllText(EvidencePath("slope-contracts.txt"), "PASS both directions, connected support, no jump, duration, headroom, duplicate/rejected geometry, remove and restore.\n");
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_UNDERGROUND_ART") == "1") UndergroundArtAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPLORATION") == "1")
            {
                LocalExplorationAuthoring.Install();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVE_TORCH") == "1") CaveTorchAuthoring.Install();
                VerifyLocalExplorationContracts();
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANOPY_EDGE") == "1") BackdropGroveAuthoring.SoftenOriginalSkyline();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESTORE_FOREST") == "1") BackdropGroveAuthoring.RestoreOriginalForest();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROVE_VARIATION") == "1") BackdropGroveAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVERNS") == "1") DemoCavernAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEEDED_BACKDROP") == "1") BackdropLandscapeAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOREST_SCENERY") == "1") ForestSceneryAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOOD_SELF_SUFFICIENCY") == "1")
            {
                CultivationWaterAuthoring.ApplyNaturalWaterForBatch();
                var cropWater = new DungeonStory.Tests.WorldContracts.CultivationContractTests();
                cropWater.WateringConsumesRawItemOrPipeFluidAccordingToSiteAndPreservesOtherWater(false);
                cropWater.WateringConsumesRawItemOrPipeFluidAccordingToSiteAndPreservesOtherWater(true);
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.SingleDoorOpeningPreservesRoomsAccessAndActorHeight();
                DungeonStory.Tests.WorldContracts.NavigationRoutesTests.ActorHeightRejectsLowCeilingsAndLiveUpperWalls();
                DungeonStory.Tests.WorldContracts.RestockBeltTests.StorageTargetsFeedConsumersWhileRetainingTransferAndReservationBoundaries("raw-water");
                DungeonStory.Tests.WorldContracts.RestockBeltTests.StorageTargetsFeedConsumersWhileRetainingTransferAndReservationBoundaries("food:grain");
                File.WriteAllText(EvidencePath("water-contracts.txt"), "PASS manual raw-water and pipe fluid inputs, no substitution, refill and item conservation.\n");
                File.WriteAllText(EvidencePath("door-contracts.txt"), "PASS single authored door opening, rooms, access, taller body and low ceiling rejection.\n");
                File.WriteAllText(EvidencePath("stock-contracts.txt"), "PASS raw-water/grain warehouse-to-consumer stock, reservations, cancellation, retained working stock and surplus recovery.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WATER_FIXATION_CHECK")=="1")
            {
                ResidentBreakdownEpisodeTests.VerifyWaterSourceReevaluation();
                File.WriteAllText(EvidencePath("water-fixation-contracts.txt"), "PASS exhausted source reselection, physical travel, reload, water conservation and no free recovery without water.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_DAILY_BUDGET")=="1")
                WorldCalendarAuthoring.ApplyDemoDailyConsumption();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_ROUTE_CHECK")=="1")
            {
                NavigationRoutesTests.VerifyCostOnlyQueries();
                NavigationRoutesTests.WorkSelectionSkipsBlockedCandidatesAndRechecksAfterCancellationAndWallChange();
                NavigationRoutesTests.RejectedPartialWorkStepCanBeCancelledAndRedirectedWithoutMovingThroughTheBlockedEdge();
                NavigationRoutesTests.ActivityFacilitySelectionUsesTheActualRouteAndExcludesUnreachableCandidates();
                NavigationRoutesTests.ActivityFacilitySelectionDoesNotReplaceAnAssignedWorkRouteOrItsMaterialReservation();
                new WaterNavigationContractTests().SurfaceWetnessKeepsWalkingSpeedAndWadingInvalidatesTheRoute();
                File.WriteAllText(EvidencePath("care-route-contracts.txt"), "PASS route-cost service selection, in-progress work and reservation preservation, thin wetness and wading cache invalidation.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CUSTOMER_INTAKE_CHECK")=="1")
            {
                CustomerIntakeTests.Verify();
                File.WriteAllText(EvidencePath("customer-intake-contracts.txt"), "PASS customer urgent stock intake, dining continuity, cancellation/reload conservation and peaceful rescue.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_STAFF_ROUTE_CHECK")=="1")
            {
                NearestCookStationTests.Verify();
                File.WriteAllText(EvidencePath("staff-route-contracts.txt"), "PASS nearest reachable cooking station, unreachable alternative, cancellation preserves food and seats.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_STORED_DRINK_INSTALL")=="1")
            {
                PrimitiveCareAuthoring.ConnectStoredDrinkPickup();
                var drinkTests = new PrimitiveCareTakeoverTests();
                drinkTests.StoredDrinkingWaterWithoutAServiceSeatMovesAndConsumesOneSafeUnit(false);
                drinkTests.StoredDrinkingWaterWithoutAServiceSeatMovesAndConsumesOneSafeUnit(true);
                drinkTests.StoredDrinkCancellationReleasesItsReservationAndReloadConsumesItOnce();
                File.WriteAllText(EvidencePath("stored-drink-contracts.txt"), "PASS safe stock drinking: facility and stockpile approach, one unit, cancellation and checkpoint restart conservation.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_EPISODES")=="1")
            {
                PrimitiveCareAuthoring.Install(); SanitationAuthoring.Install(); ResidentBreakdownAuthoring.Install();
                Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"),Is.True);
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRIMITIVE_OPERATING")=="1")
            { PrimitiveCareAuthoring.Install(); SanitationAuthoring.Install(); CheckPrimitiveCareContracts(); }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_PARTICLES")=="1")
                LivingParticleAuthoring.Install();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_COOKING_SURFACE")=="1")
                DiningLifeAuthoring.UpdateCookingSurfaces();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKPIECES")=="1" &&
               System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_MOTION")!="1")
            {
                WorksiteVisualAuthoring.Install();
                ProductionOrderTests.PausedOperatorLeavesCompletionToTheArrivingCoworker();
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKPIECE_QUEUE")=="1")
                {
                    BuffetPlanTests.InterruptedCookingPreservesItsBatchAcrossJsonReload(false);
                    BuffetPlanTests.InterruptedCookingPreservesItsBatchAcrossJsonReload(true);
                    ResearchContractTests.ResumeTokenKeepsExactQueuedResearchAndRejectsCancelledGeneration();
                    new CultivationContractTests().ResumeTokenRetainsProgressAndRejectsChangedCropOperation();
                    InformationOfficeTests.ResumeTokenRetainsSessionAndRejectsReplacementRequest();
                    ProductionOrderTests.YieldedWorkerHaulsThenResumesStoredBatch(false);
                    ProductionOrderTests.YieldedWorkerHaulsThenResumesStoredBatch(true);
                    new CharacterOrdersTests().YieldedDirectiveRestoresWithoutInterruptingReplacementWork(false);
                    new CharacterOrdersTests().YieldedDirectiveRestoresWithoutInterruptingReplacementWork(true);
                    new CharacterOrdersTests().NewDirectiveAtTheSameStationCapturesItsOwnWorkAndResumesExactlyThatWork();
                    new CharacterOrdersTests().LegacyDeferredIdentityIsRecoveredOrFailsWithoutInterruptingReplacementWork(false);
                    new CharacterOrdersTests().LegacyDeferredIdentityIsRecoveredOrFailsWithoutInterruptingReplacementWork(true);
                    ProductionOrderTests.DragOrderIsStableAndInvalidCommandsAreAtomic();
                    ProductionOrderTests.ProductionOrderIdentitySurvivesReloadAndRejectsDuplicates();
                    ProductionOrderTests.DesignatedWorkerArrivesBeforeYieldAndPendingSavePreservesWork(false);
                    ProductionOrderTests.DesignatedWorkerArrivesBeforeYieldAndPendingSavePreservesWork(true);
                    ProductionOrderTests.StoredWorkpiecesResumeCancelAndRestoreIndependently();
                    MixedProductionOrderTests.MissingInputsDoNotBlockReadyRequests();
                    MixedProductionOrderTests.AutomaticWorkpieceWaitsForManualRequestThenResumes();
                    MixedProductionOrderTests.RestoredMixedQueueUsesEachRecipe(false);
                    File.WriteAllText(EvidencePath("station-resumption-contracts.txt"), "PASS cooking interruption/transfer/cancel/JSON and stock conservation; automatic and directed haul-then-resume before same-priority new haul; exact production IDs and invalid duplicate rejection; research/cultivation/information identity/claim/replacement/save contracts; bound directive identity, temporary refusal, legacy recovery and safe failure.\n");
                }
                var queued = ProductionOrderTests.CreateStaffedScene();
                Assert.That(queued.Facilities.TryQueueProduction("kiln",3),Is.True);
                Assert.That(queued.Facilities.TryQueueProduction("kiln",2),Is.True);
                ProductionOrderTests.ReachSecondBatch(queued);
                Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(
                    DungeonStory.World.Persistence.GridWorldPersistence.CaptureForSceneReload(queued),queued,out queued,out var queueError),Is.True,queueError);
                Assert.That(queued.Facilities.TryCancelProduction("kiln"),Is.True);
                ProductionOrderTests.FinishSecondOrder(queued);
                new CharacterOrdersTests().ProductionDirectiveReleasesOnlyTheWorkerWhenCancelled();
                File.WriteAllText(EvidencePath("workpiece-contracts.txt"),"PASS retained batch handover, unassigned checkpoint, explicit cancellation/stock release, completion journal and directed-work cancellation.\n");
            }
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SWIMMING")=="1")SwimmingContentAuthoring.Configure();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_SURFACES")=="1")SlimeSpeciesAuthoring.UpdateContactAppearance();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_LIQUID")=="1")SlimeLiquidAuthoring.Install();
            else if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DINING_LIFE")=="1")DiningLifeAuthoring.Install();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CARRIED_ART")=="1")CarriedGoodsAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CURRENT_BODIES") == "1") CurrentCharacterBodyAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME") == "1") SlimeSpeciesAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_DETAILS") == "1") AuthorLivingDetailContent();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUTHOR_DOOR_ART") == "1") PixelEnvironmentAuthoring.ImportDoorPoses();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUTHOR_STATE_DETAILS") == "1") AuthorStateDetailContent();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUTHOR_PERSONAL_CARE") == "1") PersonalCareContentAuthoring.Ensure();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUTHOR_PIXEL_WALK") == "1")
                AsepriteCharacterAuthoring.TuneSharedPixelWalk();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BEDSIDE_LAYERS") == "1")
                PixelEnvironmentAuthoring.AlignExistingBedArtworkPoses();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_REUSE_VISUAL_CONTENT") != "1")
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_WETNESS") == "1") CharacterWetnessAuthoring.Install();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_DETAILS") == "1") CharacterWetnessAuthoring.RefineWaterDetails();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CLOTHING_LAYERS") == "1") UnderwearLayersAuthoring.Install();
            }
            RequireBatch();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BLACK_SINEW") == "1") VerifyBlackSinewContracts();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PIXEL_ENVIRONMENT_AUTHOR") == "1")
                PixelEnvironmentAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HEALTH_AUTHOR") == "1")
            {
                HealthExpansionAuthoring.Install();
                HealthExpansionVerification.VerifyAutomaticMedication();
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_EXPANSION") == "1" &&
                System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_HEALTH_VERIFY") == "1") HealthExpansionVerification.VerifyMedicalRequests();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MANUAL_WATER") == "1") VerifyManualWaterContracts();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DRAINAGE") == "1" &&
                System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DRAINAGE_SKIP_CONTRACTS") != "1")
                VerifyDrainageContracts();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE") == "1")
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE_SKIP_CONTRACTS") != "1")
                    VerifyWaterCycleContracts();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE_CONTRACT_ONLY") == "1")
                { Finish(true, "WATER_CYCLE_CONTRACTS=PASS"); return; }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CALENDAR_COST_ONLY") == "1")
            {
                VerifyCalendarCost(); Finish(true, "CALENDAR_COST diagnostic complete; see calendar-cost.txt."); return;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_TERRAIN") == "1")
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_SKIP_CONTRACTS") != "1")
                    VerifyNaturalEnvironmentContracts();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_CONTRACT_ONLY") == "1")
                { Finish(true, "NATURAL_ENVIRONMENT_CONTRACTS=PASS"); return; }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_WATER_DAY") == "1") CultivationWaterAuthoring.ApplyNaturalWaterForBatch();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_ART") == "1") CropStageArtAuthoring.Install();
            bool textOnly = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") != null || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_UI_TEXT_ONLY") == "1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") != null || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != null;
            if (textOnly && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXCAVATION") == "1")
            {
                ExcavationContractTests.RunAll();
                DemoSceneAuthoring.EnsureExcavationTerrain();
                DemoSceneAuthoring.EnsureUndergroundTerrain();
                Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
                File.WriteAllText(EvidencePath("excavation-contracts.txt"), "PASS excavation public contracts.\n");
            }
            if (textOnly && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATURAL_RESOURCES") == "1")
            { DemoSceneAuthoring.EnsureNaturalResources(); DemoSceneAuthoring.EnsureStartingServices(); }
            if (textOnly && (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CALENDAR") == "1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEATHER_SCHEDULE") == "1")) WorldCalendarAuthoring.EnsureAssets();
            if (textOnly && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_MAP") == "1") ConfigureHealthStatusParts();
            SessionState.SetBool(DemoProofKey + ".textOnly", textOnly);
            if (!textOnly)
            {
                WorldHudContentAuthoring.Apply();
                ResidentMoodTests.BreakdownMatchesMoodAndPreservesEventsThroughRestore();
                VerifyDemoStartContracts();
            }
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(DemoProofKey, true);
            SessionState.SetFloat(DemoProofKey + ".start", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene("Assets/Scenes/DemoTitle.unity");
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        private static void InstallDemoProof()
        { EditorApplication.update -= ObserveDemoProof; EditorApplication.update += ObserveDemoProof; }
        private static void ObserveDemoProof()
        {
            if (!SessionState.GetBool(DemoProofKey, false)) return;
            try
            {
                // Four 20 Hz clips write 2,700 PNGs; keep a bounded capture-I/O budget.
                // The sinew film includes 100 real/game seconds of exposure plus a cancelled
                // operation, a restored retry, material delivery, treatment and removal.
                // Run-05 reached treatment at 168 game seconds before the old 180s UI limit.
                // Eighteen bounded 4x clips include three long sleep/collapse scenes.
                // Cave route includes a normal night of sleep and several real material trips.
                // Core research adds 1050 work at 4x with the capture's 50% active-work allowance.
                double deadline = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") != null ? 900 : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != null ? 900 : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") != null ? 900 + 1050 / (4 * .5) : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRST_HOSPITALITY")=="1" ? 900 : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVE_TORCH")=="1" ? 450 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TERRAIN_HAUL")=="1" ? 300 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOOD_SELF_SUFFICIENCY")=="1" ? 1500 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_ART")=="1" ? 600 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_OPERATION")=="1" ? 1200 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_EPISODES")=="1" ? 480 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GAMEPLAY_FILM") == "1" ? 600 :
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BLACK_SINEW") == "1" ? 300 :
                    // 90s operation + 15s combat + 300 game seconds at 4x + scene/load/capture overhead.
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRIMITIVE_OPERATING") == "1" ? 300 : 180;
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(DemoProofKey + ".start", 0) > deadline)
                    throw new TimeoutException("Demo start verification timed out.");
                if (!EditorApplication.isPlaying) return;
                if (demoProof == null) { Application.logMessageReceived += DemoLog; demoProof = SessionState.GetBool(DemoProofKey + ".textOnly", false) ? CapturePlayerText() : CaptureDemoStart(); }
                if (demoError != null) throw new InvalidOperationException(demoError);
                if (demoProof.MoveNext()) return;
                EndDemoProof(true, System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != null
                    ? "HYGIENE_EQUIPMENT=PASS controlled Demo stations, actual residents, physical wear/return/service and JSON restoration; see hygiene-equipment-play.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") != null
                    ? "CORE_RESEARCH=PASS actual Demo core research, physical upgrade, cancellation and JSON restoration; see core-research-play.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_PATH")=="1"
                    ? "CHARACTER_PATH=PASS actual selection, movement, redirection, arrival and deselection; see character-path.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MAP_SIZE")=="1"
                    ? "MAP_SIZE=PASS actual UI selection, generated dimensions, central settlement and cross-size restore; see map-size.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CENTERED_LANDSCAPE")=="1"
                    ? "CENTERED_LANDSCAPE=PASS actual new game, center and edge renders, instant camera coverage, save restoration; see landscape.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STONE_START")=="1"
                    ? "STONE_START=PASS actual fresh game, rations, gathering, storage, construction and restore; see stone-start.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_EPISODES")=="1"
                    ? "BREAKDOWN_EPISODES=CAPTURED 18 real host variants; see breakdown-episodes/observations.txt and per-clip traces. Functional assertions are separate."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEWAGE") == "1"
                    ? "SEWAGE=PASS actual water/pollutant conservation, cancellation, power loss, restore and clean discharge; see sewage.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRIMITIVE_OPERATING") == "1"
                    ? "PRIMITIVE_OPERATING=PASS; see primitive-care.txt, primitive-contracts.txt and autonomous-operation.txt for actual results and scoped operating observations."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GAMEPLAY_FILM") == "1"
                    ? "GAMEPLAY_FILM=PASS; see gameplay-film/results.txt for the selected scenes and continuous frame traces."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NEAR_MEADOW") == "1"
                    ? "NEAR_MEADOW=PASS; see near-meadow-checks.txt and actual game captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAMERA_ZOOM") == "1"
                    ? "CAMERA_ZOOM=PASS; see zoom-checks.txt for wheel, cursor anchor, UI blocking and zoom limits."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BEDSIDE_LAYERS") == "1"
                    ? "BEDSIDE_LAYERS=PASS actual bedside procedure; inspect bedside-working.png and continuous frames."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BLACK_SINEW") == "1"
                    ? "BLACK_SINEW=PASS; see black-sinew-outcome.txt and actual captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_EXPANSION") == "1"
                    ? "HEALTH_EXPANSION=PASS; see health-play.txt and actual captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DRAINAGE") == "1"
                    ? "DRAINAGE=PASS; see drainage-contracts.txt, drainage-play.txt and actual captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE") == "1"
                    ? "WATER_CYCLE=PASS; see water-treatment-play.txt or precipitation-play.txt and actual captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_TERRAIN") == "1"
                    ? "NATURAL_WATER=PASS; see water-play.txt and actual Demo captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXCAVATION") == "1"
                    ? "EXCAVATION=PASS; see excavation.txt and actual Demo captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATURAL_RESOURCES") == "1"
                    ? "NATURAL_RESOURCES=PASS; see natural-resources.txt and actual Demo captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEATHER_MIST") == "1"
                    ? "WEATHER_MIST=PASS; see weather-mist.txt and actual Demo captures."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEATHER_SCHEDULE") == "1"
                    ? "WEATHER_SCHEDULE=PASS; see weather-schedule.txt and actual Demo PNGs."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CALENDAR") == "1"
                    ? "CALENDAR=PASS actual Demo clock, daylight, seasons, pause/speed/save; see calendar.txt and calendar PNGs."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SILHOUETTE_EDITOR") == "only"
                    ? "SILHOUETTE_EDITOR=PASS; see silhouette-editor.txt and actual Editor panel PNG."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTENT_EDITOR") == "only"
                    ? "CONTENT_EDITOR=PASS; see content-editor.txt and actual Editor panel PNG."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_MAP") == "1"
                    ? "HEALTH_MAP=PASS actual Demo health UI; see health-map.txt and health PNGs."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STAIR_CLEARANCE") == "1"
                    ? "STAIR_CLEARANCE=PASS actual loaded stairs traversal; see stairs.txt and frames."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CUSTOMER_OUTLINE") == "1"
                    ? "CUSTOMER_OUTLINE=PASS restored actual Demo customers and selection; see customer-outline.txt and PNGs."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENEMY_OUTLINE") == "1"
                    ? "ENEMY_OUTLINE=PASS actual ally/hostile display and selection; see enemy-outline.txt and PNGs."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SWIMMING") == "1"
                    ? "SWIMMING=PASS actual transit/leisure, cancellation, JSON resume and water conservation; see swimming.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_A1") == "1"
                    ? "OVERFITTING_A1=PASS public contracts, authored scenario settings, actual new Demo and movement/save restore; see a1-contracts.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_REFACTOR") == "1"
                    ? "BOUNDARY_REFACTOR=PASS actual assembly boundaries, safe art install, public creation contracts, new Demo and previous-save restore; see boundary-refactor.txt."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROOF_JOINT") == "1"
                    ? "ROOF_JOINT=PASS actual left/right/T junctions and roof remove/restore; see roof-joint screenshots."
                    : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FACILITY_GRID") == "1"
                    ? "FACILITY_GRID=PASS native64 art, occupied shape, placement rejection, save restore and actual Demo screenshots."
                    : SessionState.GetBool(DemoProofKey + ".textOnly", false)
                    ? "PLAYER_TEXT=PASS actual health/social UI labels, stable dropdown IDs and sleeping assignment; QHD UI capture."
                    : "DEMO_START_PLAY=PASS title, non-origin settlement, locked reroll, preview-to-live roster, dedicated save and continue.");
            }
            catch (Exception error) { EndDemoProof(false, error.ToString()); }
        }
        private static void DemoLog(string condition, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) demoError = condition + "\n" + stack; }
        private static void EndDemoProof(bool passed, string detail)
        {
            SessionState.SetBool(DemoProofKey, false); Application.logMessageReceived -= DemoLog;
            (demoProof as IDisposable)?.Dispose(); demoProof = null;
            File.WriteAllText(EvidencePath("demo-start-play.txt"), detail);
            Finish(passed, detail);
        }

        private static System.Collections.Generic.Dictionary<string, double> CheckStartingLevels(VisualElement root, DemoScenarioSO scenario)
        {
            var details = root.Q("resident-details");
            var skills = details.Q("resident-skills");
            var comparison = root.Q("team-comparison").Q(className: "selected");
            string actor = details.Q<Label>("resident-name").text;
            Assert.That(comparison.Q<Label>(className: "team-name").text, Is.EqualTo(actor));
            Assert.That(scenario.BackgroundChoices.Select(story => story.label), Does.Contain(details.Q<Label>("resident-story").text));
            Assert.That(details.Q("resident-aptitudes").Query<Label>(className: "bio-chip").ToList(), Is.Not.Empty);
            Assert.That(root.Q("roster-screen").Query<Label>().ToList().Any(l => l.text.Contains("(XP)")), Is.False);

            var displayed = new System.Collections.Generic.Dictionary<string, double>();
            foreach (var (skill, _, _) in scenario.InspectorSkills())
            {
                var number = skills.Q<Label>(skill.Id);
                Assert.That(number, Is.Not.Null, skill.Id);
                Assert.That(comparison.Q<Label>(skill.Id).text, Is.EqualTo(number.text), skill.Id);
                // Preserve the exact starting XP check across load and restart using the visible tooltip.
                var xp = System.Text.RegularExpressions.Regex.Match(number.parent.tooltip, @"경험치\s+(\d+)");
                Assert.That(xp.Success, Is.True, number.parent.tooltip);
                int points = int.Parse(xp.Groups[1].Value);
                Assert.That(number.text, Is.EqualTo(new ProficiencyProgress(points).Level.ToString()), skill.Id);
                displayed.Add(skill.Id, points);
            }
            Assert.That(displayed, Is.Not.Empty);
            return displayed;
        }

        private static IEnumerator CaptureDemoStart()
        {
            using var isolatedSaves = new DemoVerificationSaveScope();
            var savedPath = isolatedSaves.Files.Original;
            try
            {
                for (int i = 0; i < 25; i++) yield return null;
                var document = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>();
                BindDemoCapture(document);
                for (int i = 0; i < 20; i++) yield return null;
                SaveDemoUi("demo-title.png");
                var root = document.rootVisualElement;
                void Click(string name)
                {
                    var button = root.Q<Button>(name);
                    Assert.That(button, Is.Not.Null, name); Assert.That(button.enabledInHierarchy, Is.True, name);
                    using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
                }
                Click("new-game");
                Assert.That(root.Q("seed-screen").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                root.Q<TextField>("seed-field").value = "bad-seed"; Click("generate-map");
                Assert.That(root.Q("map-screen").style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q<Label>("seed-error").text, Is.Not.Empty);
                Click("back-title"); Click("new-game");
                root.Q<TextField>("seed-field").value = "61429";
                for (int i = 0; i < 10; i++) yield return null;
                SaveDemoUi("demo-seed.png");
                root.Q<TextField>("seed-field").value = "61429"; Click("generate-map");
                for (int i = 0; i < 15; i++) yield return null;
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
                var region = catalog.CreateRegion(61429);
                var home = region.Cells.Select(c => c.Cell).First(c => c != region.Home && region.CanSettleAt(c, out _));
                var chart = root.Q("map-chart");
                Assert.That(region.Area.IsRectangular, Is.True);
                Assert.That(chart.worldBound.xMin, Is.EqualTo(root.worldBound.xMin).Within(1));
                Assert.That(chart.worldBound.yMin, Is.EqualTo(root.worldBound.yMin).Within(1));
                Assert.That(chart.worldBound.width, Is.EqualTo(root.worldBound.width).Within(1));
                Assert.That(chart.worldBound.height, Is.EqualTo(root.worldBound.height).Within(1));
                Assert.That(root.Q("seed-screen").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                // UI automation uses the documented axial projection; game selection still handles the actual pointer event.
                float w = chart.contentRect.width, h = chart.contentRect.height;
                float size = Mathf.Max(w / (Mathf.Sqrt(3) * 2 * region.Area.HalfColumns), h / (3 * region.Area.HalfRows - 1));
                foreach (float x in new[] { 1f, w - 1 })
                    foreach (float y in new[] { 1f, h - 1 })
                    {
                        using var corner = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = chart.LocalToWorld(new Vector2(x, y)) });
                        corner.target = chart; chart.SendEvent(corner);
                        Assert.That(root.Q<Label>("map-selection").text, Is.Not.EqualTo("지역 밖"), "Viewport corners must have real selectable terrain.");
                    }
                var local = new Vector2(w * .5f + Mathf.Sqrt(3) * (home.Q + home.R * .5f - .25f) * size, h * .5f + home.R * 1.5f * size);
                using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = chart.LocalToWorld(local) }))
                { down.target = chart; chart.SendEvent(down); }
                Assert.That(root.Q<Button>("choose-residents").enabledInHierarchy, Is.True, root.Q<Label>("map-error").text);
                for (int i = 0; i < 10; i++) yield return null;
                var info = root.Q("map-selection-panel").worldBound;
                Assert.That(info.xMin, Is.LessThan(w * .1f));
                Assert.That(info.yMin, Is.GreaterThan(h * .45f));
                Assert.That(info.yMax, Is.LessThan(root.Q("back-seed").worldBound.yMin));
                SaveDemoUi("demo-settlement.png");
                Click("back-seed");
                Assert.That(root.Q<TextField>("seed-field").value, Is.EqualTo("61429"));
                Click("generate-map");
                for (int i = 0; i < 10; i++) yield return null;
                using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = chart.LocalToWorld(local) }))
                { down.target = chart; chart.SendEvent(down); }
                Click("choose-residents");
                for (int i = 0; i < 15; i++) yield return null;
                Assert.That(root.Q<Label>("start-error").text, Is.Empty);
                root.Q<Toggle>("lock-resident").value = true;
                var before = root.Q<ScrollView>("resident-details").Query<Label>().ToList().Select(l => l.text).ToArray();
                Click("reroll-all");
                CollectionAssert.AreEqual(before, root.Q<ScrollView>("resident-details").Query<Label>().ToList().Select(l => l.text).ToArray());
                string name = (string)root.Q<Label>("resident-name").userData;
                string visibleName = root.Q<Label>("resident-name").text;
                var displayed = CheckStartingLevels(root, isolatedSaves.Scenario);
                for (int i = 0; i < 15; i++) yield return null;
                SaveDemoUi("demo-residents.png");
                var details = root.Q<ScrollView>("resident-details");
                details.scrollOffset = new Vector2(0, 10000);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(details.contentViewport.worldBound.yMax, Is.LessThanOrEqualTo(root.Q("reroll-one").worldBound.yMin), "Character details must not cover their controls.");
                int residentCount = root.Query<Button>(className: "resident-card").ToList().Count;
                Assert.That(root.Q("team-comparison").Query<Label>().ToList().Count, Is.GreaterThan(displayed.Count * residentCount), "The roster must display all residents and authored skills.");
                Assert.That(root.Query<Image>().ToList().Count, Is.GreaterThanOrEqualTo(residentCount + 1), "Real character sprites must appear in the roster and inspector.");
                SaveDemoUi("demo-resident-details.png");
                ReleaseDemoCapture(); Click("begin-game");
                while (SceneManager.GetActiveScene().name != "Demo") yield return null;
                for (int i = 0; i < 20; i++) yield return null;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>();
                Assert.That(host.World, Is.Not.Null);
                Assert.That(host.World.Campaign.Region.Home, Is.EqualTo(home));
                Assert.That(host.World.CharacterDisplayName(name), Is.EqualTo(visibleName));
                foreach (var pair in displayed)
                { Assert.That(host.World.TryReadProficiency(name, pair.Key, out var value), Is.True); Assert.That(value, Is.EqualTo(pair.Value)); }
                Assert.That(host.World.Residents.GetTraits(name), Is.Not.Null);
                host.SetSimulationSpeed(0);
                document = host.GetComponent<UIDocument>(); root = document.rootVisualElement;
                BindDemoCapture(document);
                for (int i = 0; i < 25; i++) yield return null;
                SaveDemoGame("demo-gameplay.png");
                Assert.That(host.GetComponent<GridSandboxTools>().SavePath, Is.EqualTo(isolatedSaves.Files.Current));
                foreach (var step in VerifyDemoPlayHud(root, Click)) yield return step;
                root.Q<Foldout>("game-menu").value = true; Click("save");
                if (root.Q<Button>("demo-overwrite") != null) Click("demo-overwrite");
                ReleaseDemoCapture(); root.Q<Foldout>("game-menu").value = true; Click("demo-return-title");
                Click("demo-return-unsaved");
                while (SceneManager.GetActiveScene().name != "DemoTitle") yield return null;
                for (int i = 0; i < 20; i++) yield return null;
                document = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>(); root = document.rootVisualElement;
                Click("continue-game");
                Click("demo-load-current");
                while (SceneManager.GetActiveScene().name != "Demo") yield return null;
                for (int i = 0; i < 25; i++) yield return null;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>();
                Assert.That(host.World.Campaign.Region.Home, Is.EqualTo(home));
                Assert.That(host.World.CharacterDisplayName(name), Is.EqualTo(visibleName));
                foreach (var pair in displayed)
                { Assert.That(host.World.TryReadProficiency(name, pair.Key, out var value), Is.True); Assert.That(value, Is.EqualTo(pair.Value)); }
                File.WriteAllText(EvidencePath("demo-selected-start.txt"), "seed=61429\nhome=" + home + "\nresident=" + name + "\n" + string.Join("\n", displayed.Select(p => p.Key + "=" + p.Value)));
                root = host.GetComponent<UIDocument>().rootVisualElement;
                root.Q<Foldout>("game-menu").value = true;
                Click("demo-return-title");
                Click("demo-return-unsaved");
                while (SceneManager.GetActiveScene().name != "DemoTitle") yield return null;
                for (int i = 0; i < 20; i++) yield return null;
                byte[] damaged = System.Text.Encoding.UTF8.GetBytes("invalid-demo-save");
                File.WriteAllBytes(savedPath, damaged);
                root = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>().rootVisualElement;
                Click("continue-game");
                Click("demo-load-original");
                while (SceneManager.GetActiveScene().name != "Demo") yield return null;
                for (int i = 0; i < 25; i++) yield return null;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>(); root = host.GetComponent<UIDocument>().rootVisualElement;
                Assert.That(root.Q<Button>("demo-return-title"), Is.Null);
                Click("demo-return-unsaved");
                while (SceneManager.GetActiveScene().name != "DemoTitle") yield return null;
                CollectionAssert.AreEqual(damaged, File.ReadAllBytes(savedPath), "Failed restoration must preserve the original slot.");
            }
            finally
            {
                ReleaseDemoCapture();
            }
        }
        private static void CheckResidentOverview(VisualElement root, string actor)
        {
            var world = host.World;
            Assert.That(root.Q<Label>("selection-name").text, Is.EqualTo(world.CharacterDisplayName(actor)));
            Assert.That(world.Bodies.TryReadAge(actor, out var age), Is.True);
            Assert.That(world.Bodies.TryReadSex(actor, out var sex), Is.True);
            var label = sex switch
            {
                CharacterSex.Female => "여성",
                CharacterSex.Male => "남성",
                CharacterSex.Asexual => "무성",
                CharacterSex.Unknown => "미상",
                _ => throw new ArgumentOutOfRangeException(nameof(sex))
            };
            var inspector = root.Q<ScrollView>("facility-controls");
            var overview = inspector.Q("character-overview");
            Assert.That(inspector.worldBound.height, Is.EqualTo(112f).Within(.5f));
            Assert.That(overview.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(overview.childCount, Is.EqualTo(2));
            Assert.That(overview.Q<Label>("character-identity").text,
                Is.EqualTo($"던전 소속, {label}, {(int)age.Years}세"));
            float bottom = root.Q("selection-name").worldBound.yMax;
            foreach (var field in new[] { "character-identity", "character-action" })
            {
                var row = overview.Q<Label>(field);
                Assert.That(row.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), field);
                Assert.That(row.worldBound.yMin, Is.GreaterThanOrEqualTo(bottom - 1), field);
                Assert.That(string.IsNullOrWhiteSpace(row.text), Is.False, field);
                Assert.That(row.isElided, Is.False, field);
                bottom = row.worldBound.yMax;
            }
            Assert.That(bottom, Is.LessThanOrEqualTo(inspector.contentViewport.worldBound.yMax + 1));
            Assert.That(inspector.verticalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        }

        private static void CheckInspectorTabBacking(VisualElement strip, Rect frame)
        {
            // The tab strip overhangs the SlateBrass frame by one logical pixel on each side.
            Assert.That(strip.resolvedStyle.backgroundColor.a, Is.EqualTo(1f));
            Assert.That(strip.worldBound.yMax, Is.EqualTo(frame.yMin).Within(.5f));
            Assert.That(strip.worldBound.xMin, Is.EqualTo(frame.xMin - 1).Within(.5f));
            Assert.That(strip.worldBound.xMax, Is.EqualTo(frame.xMax + 1).Within(.5f));
            var backing = new Vector2(strip.worldBound.xMax - 8f, strip.worldBound.center.y);
            Assert.That(strip.panel.Pick(backing), Is.SameAs(strip));
        }

        private static ScrollView CheckResidentTabs(VisualElement root, Rect frame, string active = null)
        {
            var inspector = root.Q<ScrollView>("facility-controls");
            var strip = inspector.Q("inspect-tabs");
            var expansion = inspector.Q<ScrollView>("inspect-expansion");
            Assert.That(inspector.worldBound, Is.EqualTo(frame));
            Assert.That(frame.width / root.worldBound.width, Is.LessThanOrEqualTo(.30f));
            Assert.That(frame.height / root.worldBound.height, Is.LessThanOrEqualTo(.62f));
            Assert.That(strip.parent, Is.SameAs(inspector));
            Assert.That(expansion.parent, Is.SameAs(inspector));
            Assert.That(inspector.contentContainer.Contains(strip), Is.False);
            Assert.That(expansion.contentContainer.Contains(root.Q("inspect-pages")), Is.True);
            CheckInspectorTabBacking(strip, frame);
            Assert.That(inspector.Q("character-overview").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(inspector.Q("selection-summary").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(inspector.Q("selection-facts").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(inspector.Q("facility-close"), Is.Null);
            var profile = inspector.Q<Button>("inspect-profile");
            Assert.That(profile.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(profile.Q<Label>().text, Is.EqualTo("i"));
            Assert.That(strip.Query<Button>().ToList().Count, Is.EqualTo(6));
            foreach (var key in new[] { "info", "needs", "health", "equipment", "social", "journal" })
            {
                var button = strip.Q<Button>("inspect-tab-" + key);
                Assert.That(button.ClassListContains("tab-selected"), Is.EqualTo(key == active), key);
                Assert.That(button.worldBound.height, Is.EqualTo(key == active ? 30f : 27f).Within(.5f), key);
                Assert.That(button.worldBound.yMax, Is.EqualTo(frame.yMin - 1).Within(.5f), key);
                Assert.That(expansion.Q("inspect-page-" + key).resolvedStyle.display,
                    Is.EqualTo(key == active ? DisplayStyle.Flex : DisplayStyle.None), key);
            }
            Assert.That(expansion.resolvedStyle.display, Is.EqualTo(active == null ? DisplayStyle.None : DisplayStyle.Flex));
            if (active != null)
            {
                Assert.That(expansion.worldBound.yMax, Is.EqualTo(strip.worldBound.yMin).Within(1));
                Assert.That(expansion.worldBound.xMin, Is.EqualTo(strip.worldBound.xMin).Within(.5f));
                Assert.That(expansion.worldBound.xMax, Is.EqualTo(strip.worldBound.xMax).Within(.5f));
                Assert.That(expansion.worldBound.yMin, Is.GreaterThanOrEqualTo(0));
            }
            return expansion;
        }

        private static void CheckMedicalLayout(ScrollView panel, Rect original)
        {
            CheckResidentPageFits(panel);
            var figure = panel.Q("health-figure");
            var treatment = panel.Q("medical-panel");
            var procedure = panel.Q("medical-procedure");
            var parts = panel.Q("body-part");
            Assert.That(procedure.worldBound.width, Is.Positive);
            Assert.That(procedure.worldBound.yMax, Is.LessThanOrEqualTo(figure.worldBound.yMin));
            Assert.That(parts.worldBound.width, Is.Positive);
            // Translated UI Toolkit rects can differ in the last float bit at 1.5x.
            // Check the exact on-screen pixels and the untransformed layout size.
            float scale = uiTarget.width / panel.panel.visualTree.worldBound.width;
            Vector2Int PixelSize(Rect rect) => new Vector2Int(
                Mathf.RoundToInt(rect.xMax * scale) - Mathf.RoundToInt(rect.xMin * scale),
                Mathf.RoundToInt(rect.yMax * scale) - Mathf.RoundToInt(rect.yMin * scale));
            Assert.That(PixelSize(figure.worldBound), Is.EqualTo(PixelSize(original)));
            Assert.That(PixelSize(figure.worldBound), Is.EqualTo(
                new Vector2Int(Mathf.RoundToInt(166f * scale), Mathf.RoundToInt(240f * scale))));
            Assert.That(Mathf.Approximately(figure.layout.width, 166f) && Mathf.Approximately(figure.layout.height, 240f),
                Is.True, $"Unexpected medical figure layout {figure.layout.width:R} x {figure.layout.height:R}");
            Assert.That(figure.worldBound.xMax, Is.LessThanOrEqualTo(parts.worldBound.xMin));
            Assert.That(treatment.worldBound.yMin, Is.GreaterThanOrEqualTo(figure.worldBound.yMax));
            Assert.That(treatment.worldBound.xMax, Is.LessThanOrEqualTo(panel.contentViewport.worldBound.xMax + 1));
            Assert.That(panel.contentViewport.worldBound.Contains(figure.worldBound.center), Is.True);
            Assert.That(figure.panel.Pick(figure.worldBound.center), Is.SameAs(figure));
        }

        private static void CheckResidentPageFits(ScrollView panel)
        {
            Assert.That(panel.scrollOffset.y, Is.EqualTo(0).Within(.5f));
            Assert.That(panel.verticalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(panel.contentContainer.worldBound.height, Is.LessThanOrEqualTo(panel.contentViewport.worldBound.height + .5f));
        }

        private static void CheckResidentInfo(ScrollView panel, string actor)
        {
            CheckResidentPageFits(panel);
            var sheet = panel.Q("resident-info");
            Assert.That(sheet.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var bounds = panel.contentViewport.worldBound;
            foreach (var label in sheet.Query<Label>().ToList())
            {
                Assert.That(label.text, Is.Not.Null.And.Not.Empty, label.name);
                Assert.That(label.isElided, Is.False, label.text);
                var rect = label.worldBound;
                Assert.That(rect.height, Is.GreaterThan(0), label.text);
                Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(bounds.xMin - 1), label.text);
                Assert.That(rect.xMax, Is.LessThanOrEqualTo(bounds.xMax + 1), label.text);
                Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(bounds.yMin - 1), label.text);
                Assert.That(rect.yMax, Is.LessThanOrEqualTo(bounds.yMax + 1), label.text);
            }
            foreach (var row in sheet.Query(className: "bio-row").ToList())
            {
                Assert.That(row[0].worldBound.xMax, Is.LessThan(row[1].worldBound.xMin), row[2].name);
                Assert.That(row[1].worldBound.xMax, Is.LessThan(row[2].worldBound.xMin), row[2].name);
            }
            Assert.That(sheet.Q("resident-background").worldBound.xMax,
                Is.LessThanOrEqualTo(sheet.Q("resident-skills").worldBound.xMin + 1));
            Assert.That(sheet.Q<Label>("resident-story").text, Does.Not.Contain("\n"));
            Assert.That(sheet.Q("resident-story").parent.tooltip, Is.Not.Empty);
            var world = host.World;
            System.Collections.Generic.List<Label> Chips(string group)
            {
                var container = sheet.Q(group);
                var chips = container.Query<Label>(className: "bio-chip").ToList();
                Assert.That(container.tooltip, Is.Null.Or.Empty, group);
                foreach (var chip in chips)
                {
                    Assert.That(chip.ClassListContains("hud-hint"), Is.True, chip.name);
                    Assert.That(chip.tooltip, Does.Contain(chip.text), chip.name);
                    Assert.That(chip.text, Does.Not.Contain("%"), chip.name);
                }
                return chips;
            }

            var personality = Chips("resident-personality");
            foreach (var chip in personality) Assert.That(chip.tooltip, Does.Contain("%"));
            var traits = world.Residents.GetTraits(actor);
            var traitChips = Chips("resident-trait-names");
            Assert.That(traitChips.Select(x => x.text),
                Is.EqualTo(traits.Where(t => t.PersonalityAxes.Count == 0).Select(t => t.Label)));
            foreach (var trait in traits)
            {
                var chip = sheet.Q<Label>("resident-trait-" + trait.Id);
                if (trait.PersonalityAxes.Count > 0)
                {
                    Assert.That(chip, Is.Null, trait.Label);
                    foreach (var axis in trait.PersonalityAxes)
                    {
                        var tag = sheet.Q<Label>("resident-personality-" + axis);
                        if (world.Residents.ReadPersonalityAxis(actor, axis) != 0 || trait.PersonalityEffects.Length > 0)
                            Assert.That(tag, Is.Not.Null, axis);
                        if (trait.PersonalityEffects.Length > 0)
                            Assert.That(tag.tooltip, Does.Contain(trait.PersonalityEffects), axis);
                    }
                    continue;
                }
                Assert.That(chip.tooltip, Is.EqualTo(string.IsNullOrWhiteSpace(trait.Description)
                    ? trait.Label : trait.Label + "\n" + trait.Description), trait.Label);
            }
            foreach (var trait in world.Residents.ReadAcquiredTraits(actor))
                Assert.That(traitChips.Select(x => x.text), Does.Contain(trait.Title));

            var aptitudes = world.Residents.ReadAptitudes(actor);
            var work = Chips("resident-aptitudes");
            Assert.That(work.Select(x => x.text), Is.EqualTo(aptitudes.Select(a => a.Label)));
            Assert.That(work.Select(x => x.name), Is.Unique);
            foreach (var aptitude in aptitudes)
            {
                var chip = sheet.Q<Label>("resident-aptitude-" + aptitude.SkillId);
                Assert.That(chip.tooltip, Does.Contain(aptitude.Combat ? "공격 속도" : "작업 속도").And.Contain("경험치").And.Contain("피로").And.Contain("기분"));
            }
            var skillList = sheet.Q("resident-skills");
            Assert.That(skillList.Children().OfType<Label>().Select(label => label.text), Is.EqualTo(new[] { "기술" }));
            var skills = skillList.Query<Label>(className: "bio-number").ToList();
            Assert.That(skills, Is.Not.Empty);
            Assert.That(skills.Select(x => x.name), Is.Unique);
            foreach (var skill in skills)
            {
                Assert.That(world.TryReadProficiency(actor, skill.name, out var xp), Is.True, skill.name);
                var progress = new ProficiencyProgress(xp);
                Assert.That(skill.text, Is.EqualTo(progress.Level.ToString()), skill.name);
                Assert.That(skill.parent.tooltip, Does.Contain($"Lv.{progress.Level} / {ProficiencyProgress.MaximumLevel}"), skill.name);
                var hint = skill.parent.tooltip.Split('\n');
                Assert.That(hint.Length, Is.GreaterThanOrEqualTo(3), skill.name);
                Assert.That(string.IsNullOrWhiteSpace(hint[1]), Is.False, skill.name);
                Assert.That(hint[hint.Length - 1], Does.StartWith("경험치"), skill.name);
                if (progress.NextLevelExperience is double next)
                    Assert.That(skill.parent.tooltip, Does.Contain($"/ {next:0}"), skill.name);
                var bar = skill.parent.Q(className: "bio-track");
                Assert.That(bar.worldBound.width, Is.GreaterThan(0));
                Assert.That(bar[0].worldBound.width, Is.EqualTo(bar.worldBound.width * progress.Level /
                    ProficiencyProgress.MaximumLevel).Within(1f), skill.name);
            }
        }

        private static void CheckResidentNeeds(ScrollView expansion, string actor)
        {
            var viewport = expansion.contentViewport.worldBound;
            var meters = expansion.Q("need-meters");
            var mood = expansion.Q("mood-details");
            Assert.That(meters.worldBound.xMax, Is.LessThanOrEqualTo(mood.worldBound.xMin + .5f));
            Assert.That(meters.worldBound.yMin, Is.EqualTo(mood.worldBound.yMin).Within(1));
            Assert.That(expansion.scrollOffset.y, Is.EqualTo(0).Within(.5f));
            Assert.That(expansion.contentContainer.worldBound.height, Is.LessThanOrEqualTo(viewport.height + .5f));
            void CheckVisible(VisualElement item)
            {
                var box = item.worldBound;
                Assert.That(box.width, Is.Positive, item.name);
                Assert.That(box.height, Is.Positive, item.name);
                Assert.That(box.xMin, Is.GreaterThanOrEqualTo(viewport.xMin - 1), item.name);
                Assert.That(box.xMax, Is.LessThanOrEqualTo(viewport.xMax + 1), item.name);
                Assert.That(box.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 1), item.name);
                Assert.That(box.yMax, Is.LessThanOrEqualTo(viewport.yMax + 1), item.name);
            }
            var residents = host.World.Residents;
            for (int i = 0; i < residents.NeedCount; i++)
            {
                string need = residents.GetNeedId(i);
                Assert.That(residents.TryReadSatisfaction(actor, need, out var satisfaction), Is.True);
                var bar = meters.Q<ProgressBar>("need-" + need);
                if (!host.Definition.Content.ShowInNeeds(need))
                {
                    Assert.That(bar == null || bar.parent.resolvedStyle.display == DisplayStyle.None, Is.True, need);
                    continue;
                }
                Assert.That(bar, Is.Not.Null, need);
                Assert.That(bar.value, Is.EqualTo((float)satisfaction * 100).Within(1));
                Assert.That(bar.Q(className: "unity-progress-bar__progress").worldBound.height, Is.GreaterThan(5));
                CheckVisible(bar.parent);
            }
            CheckVisible(mood.Q("resident-mood").parent);
            foreach (var row in mood.Q("mood-causes").Children())
                if (row.resolvedStyle.display == DisplayStyle.Flex) CheckVisible(row);
        }

        private static IEnumerable VerifyDemoPlayHud(VisualElement root, Action<string> Click)
        {
            Assert.That(root.ClassListContains("play-hud"), Is.True);
            Assert.That(root.Q<Foldout>("game-menu").value, Is.False);
            Click("facility-panel");
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(root.Q<Foldout>("construction-options").value, Is.True);
            Assert.That(root.Q("facility-debug").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q("build-rail").worldBound.height, Is.LessThanOrEqualTo(491));
            Assert.That(root.Q("build-rail").worldBound.width, Is.LessThan(root.worldBound.width / 2));
            Assert.That(root.Q<Button>("build-bed").Q<Label>(className:"build-caption").text, Is.EqualTo("침대"));
            Assert.That(root.Q<ScrollView>("build-scroll").contentViewport.worldBound.yMax,
                Is.LessThanOrEqualTo(root.Q("toolbar").worldBound.yMin + 1));
            Click("build-bed");
            Assert.That(root.Q<DropdownField>("facility-definition").value, Is.EqualTo("bed"));
            SaveDemoGame("demo-construction.png");
            Click("build-detail-toggle");
            for (int i = 0; i < 4; i++) yield return null;
            var details = root.Q("build-details");
            Assert.That(details.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
            CheckBuildStats(details);
            Assert.That(details.Q<ScrollView>("build-description").Q<Label>(className: "build-purpose").text, Is.Not.Empty);
            Assert.That(root.Q("build-actions"), Is.Null);
            foreach (string name in new[] { "facility-rotate", "facility-preview", "facility-place" })
                Assert.That(root.Q<Button>(name).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), name);
            Click("facility-panel");
            for (int i = 0; i < 6; i++) yield return null;
            var camera = host.WorldCamera;
            var oldTarget = camera.targetTexture;
            var background = InputSystem.settings.backgroundBehavior;
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>("DemoHudQA");
            try
            {
                camera.targetTexture = uiTarget;
                var worker = host.World.Construction.Workforce.WorkerSnapshots[0];
                var position = host.GetComponent<GridFacilityView>().GetDisplayedWorkerPosition(worker, 0);
                var screen = camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(position.x, position.y, 0)));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                for (int i = 0; i < 6; i++) yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                for (int i = 0; i < 12; i++) yield return null;
                CheckResidentOverview(root, worker.Id);
                Assert.That(root.Q<Foldout>("construction-options").value, Is.False);
                Assert.That(root.Q("inspect-page-health").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("character-orders").Contains(root.Q("directed-selection")), Is.True);
                Assert.That(root.Q("directed-selection").resolvedStyle.position, Is.EqualTo(Position.Relative));
                Assert.That(root.Q("directed-selection").worldBound.xMax, Is.LessThanOrEqualTo(root.Q("selection-actions").worldBound.xMin + 1));
                Assert.That(root.Q("raid-notice").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q<Button>("inspect-tab-equipment").text, Is.EqualTo("장비"));
                var inspection = root.Q<ScrollView>("facility-controls");
                var residentFrame = inspection.worldBound;
                var expansion = CheckResidentTabs(root, residentFrame);
                Click("inspect-tab-info");
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentTabs(root, residentFrame, "info");
                Click("inspect-tab-info");
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentTabs(root, residentFrame);
                Assert.That(root.Q("debug-body-debug-tools").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Click("directed-draft");
                Assert.That(host.World.CharacterOrderQuery.IsDrafted(worker.Id), Is.True);
                Click("directed-draft");
                Assert.That(host.World.CharacterOrderQuery.IsDrafted(worker.Id), Is.False);
                foreach (var step in VerifyCommandTiles(root, Click, mouse, camera, worker.Id, position)) yield return step;
                SaveDemoGame("demo-resident-inspector.png");
                var other = host.World.Construction.Workforce.WorkerSnapshots[1];
                Click("colonist-" + other.Id);
                for (int i = 0; i < 10; i++) yield return null;
                CheckResidentOverview(root, other.Id);
                Click("inspect-tab-needs");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("inspect-page-needs").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("inspect-page-info").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("mood-details").Contains(root.Q("resident-mood")), Is.True);
                Assert.That(root.Q("inspect-page-info").Q<ProgressBar>(), Is.Null);
                CheckResidentTabs(root, residentFrame, "needs");
                CheckResidentNeeds(expansion, other.Id);
                SaveDemoGame("demo-resident-needs.png");
                var positive = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Quests.Integration.ResidentMoodEffectSO>(
                    "Assets/Settings/World/SandboxContent/DiningCulture/Happy with picture book dining.asset").Compile();
                var negative = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Quests.Integration.ResidentMoodEffectSO>(
                    "Assets/Settings/World/SandboxContent/DiningCulture/Uneasy under watching eyes.asset").Compile();
                Assert.That(host.World.Residents.TryApplyMoodEffect(other.Id, "hud-positive", positive, out _), Is.True);
                Assert.That(host.World.Residents.TryApplyMoodEffect(other.Id, "hud-negative", negative, out _), Is.True);
                float moodRefreshAt = Time.realtimeSinceStartup + .3f;
                while (Time.realtimeSinceStartup < moodRefreshAt) yield return null;
                var reasons = root.Q("mood-causes").Query<Label>().ToList();
                Assert.That(reasons.Any(label => label.text == positive.Label), Is.True);
                Assert.That(reasons.Any(label => label.text == negative.Label), Is.True);
                Assert.That(host.World.Residents.TryRead(other.Id, out var currentMood), Is.True);
                Assert.That(root.Q<ProgressBar>("resident-mood").value, Is.EqualTo((float)currentMood.Mood * 100).Within(.01));
                CheckResidentNeeds(expansion, other.Id);
                SaveDemoGame("demo-mood-effects-controlled.png");
                Click("inspect-tab-health");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("inspect-page-health").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("inspect-page-needs").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                CheckResidentTabs(root, residentFrame, "health");
                SaveDemoGame("demo-resident-health.png");
                Assert.That(root.Q("inspect-tab-work"), Is.Null);
                Assert.That(root.Q("resident-work-priorities"), Is.Null);
                Assert.That(root.Q("equipment-detail-open"), Is.Null);
                Assert.That(host.World.TryGrantStartingEquipmentForSetup(other.Id, new[] {
                    "equipment-item:clothing:underwear", EquipmentWorldTests.Shirt,
                    "equipment-item:armor:cuirass", "equipment-item:clothing:coat" }), Is.True);
                var wardrobe = host.World.EquipmentQuery.ReadLoadout(other.Id);
                string shirt = wardrobe.Single(w => w.Definition.Item == EquipmentWorldTests.Shirt).Instance;
                Click("inspect-tab-equipment");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("inspect-page-equipment").Contains(root.Q("equipment-panel")), Is.True);
                Assert.That(root.Q("equipment-panel").resolvedStyle.position, Is.EqualTo(Position.Relative));
                Assert.That(root.Q("equipment-actor").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("equipment-weapon-controls").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q<DropdownField>("equipment-worn"), Is.Null);
                Assert.That(root.Q("equipment-current").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("gear-slot-" + shirt).worldBound.width, Is.Positive);
                Assert.That(root.Query<Button>(className: "gear-slot").ToList().Count, Is.EqualTo(wardrobe.Count));
                Click("gear-slot-" + shirt);
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("gear-slot-" + shirt).ClassListContains("gear-selected"), Is.True);
                Assert.That(root.Q("gear-bag").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("gear-board").worldBound.yMax, Is.LessThanOrEqualTo(expansion.contentViewport.worldBound.yMax + 1));
                CheckResidentPageFits(expansion);
                SaveDemoGame("demo-resident-equipment.png");
                Assert.That(root.Q("equipment-list-toggle"), Is.Null);
                Assert.That(root.Q("equipment-fitting-toggle"), Is.Null);
                Assert.That(root.Q("equipment-dye-toggle"), Is.Null);
                Assert.That(root.Q("equipment-policy-open"), Is.Null);
                Assert.That(root.Q("equipment-panel").Q("dye-material"), Is.Null);
                Assert.That(root.Q("equipment-fitting").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("gear-remove").enabledSelf, Is.True);
                File.WriteAllText(EvidencePath("inspector-width.txt"), $"QHD panel {inspection.worldBound.size}, root {root.worldBound.size}.\n");
                Click("inspect-tab-needs");
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentTabs(root, residentFrame, "needs");
                Assert.That(expansion.scrollOffset.y, Is.EqualTo(0).Within(1));
                Click("inspect-tab-equipment");
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentTabs(root, residentFrame, "equipment");
                Click("gear-remove");
                CollectionAssert.AreEquivalent(wardrobe.Where(w => w.Instance != shirt).Select(w => w.Instance),
                    host.World.EquipmentQuery.ReadLoadout(other.Id).Select(w => w.Instance));
                Assert.That(root.Q("equipment-item-" + shirt), Is.Null);
                for (int i = 0; i < 6; i++) yield return null;
                SaveDemoGame("demo-equipment-after-unequip.png");
                Click("gear-bag-item-" + shirt);
                for (int i = 0; i < 4; i++) yield return null;
                Assert.That(root.Q<DropdownField>("equipment-candidate").value, Is.EqualTo(shirt));
                Click("equipment-equip");
                Assert.That(host.World.EquipmentQuery.TryReadTask(other.Id, out _), Is.True);
                Click("equipment-cancel");
                Assert.That(host.World.EquipmentQuery.TryReadTask(other.Id, out _), Is.False);
                Assert.That(host.World.IndividualItems.TryRead(shirt, out var returned) && !returned.Reserved, Is.True);
                var armed = host.World.Construction.Workforce.WorkerSnapshots[2];
                Assert.That(host.World.TryGrantStartingEquipmentForSetup(armed.Id, new[] { "equipment-item:weapon:greatsword" }), Is.True);
                Click("colonist-" + armed.Id);
                for (int i = 0; i < 6; i++) yield return null;
                Click("inspect-tab-equipment");
                for (int i = 0; i < 6; i++) yield return null;
                var sword = host.World.EquipmentQuery.ReadLoadout(armed.Id).Single(w => w.Definition.Item == "equipment-item:weapon:greatsword");
                Assert.That(sword.Bindings.Count, Is.EqualTo(2));
                Click("gear-slot-" + sword.Instance);
                Assert.That(root.Q("gear-slot-" + sword.Instance).ClassListContains("gear-selected"), Is.True);
                Assert.That(root.Query<Button>(className: "gear-slot").ToList().Count,
                    Is.EqualTo(host.World.EquipmentQuery.ReadLoadout(armed.Id).Count));
                for (int i = 0; i < 6; i++) yield return null;
                SaveDemoGame("demo-equipment-two-handed.png");
                Click("gear-remove");
                Assert.That(host.World.EquipmentQuery.ReadLoadout(armed.Id), Is.Empty);
                Assert.That(root.Q<Label>("equipment-empty"), Is.Not.Null);
                Assert.That(root.Q("gear-remove").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Click("colonist-" + other.Id);
                for (int i = 0; i < 6; i++) yield return null;
                Click("inspect-tab-equipment");
                for (int i = 0; i < 6; i++) yield return null;
                Click("equipment-open");
                for (int i = 0; i < 4; i++) yield return null;
                Click("equipment-policy-open");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("equipment-policy-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("equipment-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Click("equipment-policy-close");
                float equipmentRefreshAt = Time.realtimeSinceStartup + .3f;
                while (Time.realtimeSinceStartup < equipmentRefreshAt) yield return null;
                Assert.That(root.Q("inspect-page-equipment").Q("equipment-close"), Is.Null);
                Click("equipment-open");
                for (int i = 0; i < 4; i++) yield return null;
                Assert.That(root.Q("inspect-page-equipment").Contains(root.Q("equipment-panel")), Is.False);
                Click("equipment-close");
                Click("inspect-tab-info");
                Assert.That(root.Q("equipment-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Click("work-board-open");
                for (int i = 0; i < 8; i++) yield return null;
                var workCell = root.Q("work-row-" + other.Id).Q<Button>("work-construction");
                int priority = host.World.Residents.WorkPriority(other.Id, DungeonStory.World.Residents.ResidentWorkKinds.Construction);
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = workCell; workCell.SendEvent(submit); }
                Assert.That(host.World.Residents.WorkPriority(other.Id, DungeonStory.World.Residents.ResidentWorkKinds.Construction),
                    Is.EqualTo((priority + 1) % (DungeonStory.World.Residents.ResidentWorkKinds.MaximumPriority + 1)));
                Click("work-board-open");
                Click("facility-panel");
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(root.Q<Foldout>("construction-options").value, Is.True);
                Assert.That(root.Q("build-dock").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q<Label>("selection-summary").text, Is.EqualTo("건설"));
                Click("facility-panel");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(root.Q("build-dock").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("facility-controls").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            }
            finally
            {
                camera.targetTexture = oldTarget;
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            }
            root.Q<Foldout>("game-menu").value = true;
            for (int i = 0; i < 6; i++) yield return null;
            SaveDemoGame("demo-game-menu.png");
            Click("save");
            if (root.Q<Button>("demo-overwrite") != null) Click("demo-overwrite");
            Assert.That(host.GetComponent<GridSandboxTools>().LastPersistenceError, Is.Null);
            Assert.That(root.Q<Foldout>("game-menu").value, Is.False);
            root.Q<Foldout>("game-menu").value = true; Click("load");
            Click("demo-load-current"); Click("demo-load-confirm");
            Assert.That(host.GetComponent<GridSandboxTools>().LastPersistenceError, Is.Null);
            Assert.That(root.Q<Foldout>("game-menu").value, Is.False);
            var qhd = uiTarget;
            var fullHd = new RenderTexture(1920, 1080, 24); fullHd.Create();
            try
            {
                uiTarget = fullHd; capturedPanel.targetTexture = fullHd;
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(root.Q("toolbar").worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax));
                var actor1080 = host.World.Construction.Workforce.WorkerSnapshots[1].Id;
                Click("colonist-" + actor1080);
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentOverview(root, actor1080);
                var inspection1080 = root.Q<ScrollView>("facility-controls");
                var frame1080 = inspection1080.worldBound;
                var expansion1080 = CheckResidentTabs(root, frame1080);
                Click("inspect-tab-equipment");
                for (int i = 0; i < 6; i++) yield return null;
                CheckResidentTabs(root, frame1080, "equipment");
                Assert.That(root.Q("equipment-slots").worldBound.width, Is.Positive);
                Assert.That(root.Q("equipment-slots").worldBound.xMax, Is.LessThanOrEqualTo(inspection1080.worldBound.xMax));
                SaveDemoGame("demo-resident-equipment-1080.png");
                File.AppendAllText(EvidencePath("inspector-width.txt"), $"1080p panel/root {inspection1080.worldBound.width}/{root.worldBound.width} = {inspection1080.worldBound.width / root.worldBound.width:P2}.\n");
                CheckResidentPageFits(expansion1080);
                Assert.That(root.Q("equipment-dye-toggle"), Is.Null);
                Assert.That(root.Q("equipment-panel").Q("dye-material"), Is.Null);
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                root.Q<Foldout>("game-menu").value = true;
                for (int i = 0; i < 4; i++) yield return null;
                SaveDemoGame("demo-game-menu-1080.png");
                root.Q<Foldout>("game-menu").value = false;
            }
            finally { uiTarget = qhd; capturedPanel.targetTexture = qhd; fullHd.Release(); Object.DestroyImmediate(fullHd); }
            foreach (var step in CaptureCharacterNameColors(root,Click)) yield return step;
            File.WriteAllText(EvidencePath("demo-hud.txt"), "PASS QHD build palette, resident selection, needs and mood, health tab, equipment paper doll/list selection, layered unequip/request/cancel, two-hand single-row selection, empty loadout, policy/modal transitions, work-board-only priorities, drafting, menu save/reload and 1080p layout.\n");
        }
        private static IEnumerable CaptureCharacterNameColors(VisualElement root, Action<string> click)
        {
            var original=host.World; var mapping=host.Coordinates;
            IEnumerable Refresh() { float until=Time.realtimeSinceStartup+.65f; while(Time.realtimeSinceStartup<until) yield return null; }
            void Check(string id, Color color)
            {
                var label=root.Q<Label>("selection-name");
                Assert.That(label.text,Is.EqualTo(host.World.CharacterDisplayName(id)));
                Assert.That(label.text,Does.Not.Contain(":"));
                Assert.That(label.resolvedStyle.color,Is.EqualTo(color));
                Assert.That(root.Q("character-allegiance"),Is.Null);
            }
            try
            {
                string resident=original.Construction.Workforce.WorkerSnapshots[0].Id;
                click("colonist-"+resident);
                foreach(var step in Refresh()) yield return step;
                Check(resident,Color.white); SaveDemoGame("name-resident.png");
                var visitors=CharacterRecruitmentTests.ReturningPatronBeforeArrival();
                host.ReplaceWorld(visitors,mapping);
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                foreach(var step in Refresh()) yield return step;
                Assert.That(visitors.Facilities.TryDepositItem("shelf","drinking-water",1),Is.True);
                Assert.That(visitors.Shops.TryAdmit(new CellCoord(0,0),10,1),Is.True);
                foreach(var step in Refresh()) yield return step;
                var cue=GameObject.Find("HUD event audio");
                Assert.That(cue,Is.Not.Null,"A live recruitment offer should emit one audio cue.");
                Assert.That(Object.FindFirstObjectByType<AudioListener>(),Is.Not.Null);
                var guest=visitors.Shops.Customers.Single().CharacterId;
                string guestName=visitors.CharacterDisplayName(guest);
                var saved=visitors.CaptureCheckpoint(false);
                Assert.That(DungeonStory.World.Runtime.GridWorld.TryRecreate(saved,visitors,null,out var restored,out var failure),Is.True,failure);
                Assert.That(restored.CharacterDisplayName(guest),Is.EqualTo(guestName));
                var letter=root.Q<Button>("patron-offer-"+guest);
                Assert.That(letter,Is.Not.Null);
                Assert.That(letter.worldBound.xMin,Is.GreaterThan(root.worldBound.width*.7f));
                SaveDemoGame("recruitment-notification.png");
                Assert.That(root.Q("patron-offer"),Is.Null);
                Assert.That(root.Q("facility-recruit"),Is.Null);
                host.SetSimulationSpeed(3);
                click("patron-offer-"+guest);
                Assert.That(host.SimulationSpeed,Is.EqualTo(0));
                foreach(var step in Refresh()) yield return step;
                var popup=root.Q("event-popup-overlay");
                Assert.That(popup.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("toolbar").ClassListContains("industry-active"),Is.False,"The event must not open the character inspector.");
                Assert.That(root.Q<Label>("event-popup-name").text,Is.EqualTo(guestName));
                string text=root.Q<Label>("event-popup-details").text;
                Assert.That(visitors.Patrons.TryRead(guest,out var patron),Is.True);
                var labels=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
                string originName=labels.DungeonDisplayName(patron.OriginId);
                if (patron.HomeSite!=null && visitors.Campaign.Region.TryGetSite(patron.HomeSite,out var home)) originName=home.Label;
                Assert.That(text,Does.Contain(originName));
                Assert.That(text,Does.Contain(labels.ItemDisplayName(patron.FavoriteItemId)));
                Assert.That(text,Does.Not.Contain("dungeon:"));
                Assert.That(text,Does.Not.Contain("stew"));
                var bounds=root.Q("event-popup").worldBound;
                Assert.That(bounds.xMin,Is.GreaterThan(0));
                Assert.That(bounds.xMax,Is.LessThan(root.worldBound.width));
                Assert.That(bounds.yMax,Is.LessThan(root.worldBound.height));
                SaveDemoGame("recruitment-popup.png");
                Assert.That(root.panel.Pick(new Vector2(10,10)),Is.SameAs(popup),"The modal background must intercept clicks outside the dialog.");
                click("event-popup-close");
                Assert.That(host.SimulationSpeed,Is.EqualTo(3)); host.SetSimulationSpeed(0);
                Assert.That(visitors.Patrons.AvailableOffers.Count,Is.EqualTo(1));
                click("patron-offer-"+guest);
                using(var escape=KeyDownEvent.GetPooled('\0',KeyCode.Escape,EventModifiers.None)) root.Q("event-popup").SendEvent(escape);
                Assert.That(popup.style.display.value,Is.EqualTo(DisplayStyle.None));
                Assert.That(visitors.Patrons.AvailableOffers.Count,Is.EqualTo(1));
                click("patron-offer-"+guest);
                click("event-popup-decline");
                foreach(var step in Refresh()) yield return step;
                Assert.That(root.Q<Button>("patron-offer-"+guest),Is.Null);
                Assert.That(popup.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(visitors.Residents.TryRead(guest,out _),Is.False);
                host.ReplaceWorld(restored,mapping); visitors=restored;
                foreach(var step in Refresh()) yield return step;
                Assert.That(root.Query<Button>(className:"event-letter").ToList().Count,Is.EqualTo(1));
                click("patron-offer-"+guest);
                click("event-popup-accept");
                foreach(var step in Refresh()) yield return step;
                Assert.That(visitors.Residents.TryRead(guest,out _),Is.True);
                Assert.That(visitors.CharacterDisplayName(guest),Is.EqualTo(guestName));
                Assert.That(root.Q<Button>("patron-offer-"+guest),Is.Null);
                Assert.That(popup.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(DungeonStory.World.Runtime.GridWorld.TryRecreate(visitors.CaptureCheckpoint(false),visitors,null,out var recruited,out failure),Is.True,failure);
                Assert.That(recruited.CharacterDisplayName(guest),Is.EqualTo(guestName));
                Assert.That(recruited.TryReadKinOrigin(guest,out var originAfter,out var favoriteAfter),Is.True);
                Assert.That(originAfter,Is.EqualTo(patron.OriginId)); Assert.That(favoriteAfter,Is.EqualTo(patron.FavoriteItemId));
                SaveDemoGame("recruitment-accepted.png");
                click("colonist-"+guest);
                foreach(var step in Refresh()) yield return step;
                Check(guest,Color.white); SaveDemoGame("name-recruited.png");
                var enemies=CharacterRecruitmentTests.WoundedRaiderOutsidePrison();
                host.ReplaceWorld(enemies,mapping);
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel(); click("facility-panel");
                foreach(var step in Refresh()) yield return step;
                string enemy=enemies.Defense.ReadInvader(0).CharacterId;
                root.Q<DropdownField>("external-character-choice").value=enemy;
                click("facility-inspect-external");
                foreach(var step in Refresh()) yield return step;
                Check(enemy,new Color(1,105/255f,105/255f)); SaveDemoGame("name-enemy.png");
                File.WriteAllText(EvidencePath("name-colors.txt"),"PASS display names, settlement and item labels; live right-side offer/audio; click opens standalone popup without inspector; modal pauses and blocks map; close/Esc preserve offer; decline/accept close popup and remove letter; reload restores one offer and preserves name before/after recruitment; resident white, visitor blue, hostile red.\n");
            }
            finally { host.ReplaceWorld(original,mapping); }
        }
        private static IEnumerable VerifyCommandTiles(VisualElement root, Action<string> click, Mouse mouse,
            Camera camera, string resident, Vector2 position)
        {
            IEnumerable Tap(Vector2 screen, MouseButton button = MouseButton.Left)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(button));
                for (int i=0;i<6;i++) yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                float until=Time.realtimeSinceStartup+.25f;
                while (Time.realtimeSinceStartup<until) yield return null;
            }
            Vector2 At(CellCoord cell) => camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0)));
            var draft=root.Q<Button>("directed-draft");
            Assert.That(draft.parent.name, Is.EqualTo("resident-command-buttons"));
            Assert.That(root.Q<ScrollView>("facility-controls").Contains(draft), Is.False);
            Assert.That(root.Q("selection-command-bar").worldBound.xMin,
                Is.GreaterThanOrEqualTo(root.Q("facility-controls").worldBound.xMax));
            var center=draft.worldBound.center;
            float scale=uiTarget.width/root.worldBound.width;
            var picked=root.panel.Pick(center);
            Assert.That(picked==draft || draft.Contains(picked), Is.True);
            // RenderTexture panels use explicit UI event routing; game-world input still goes through InputSystem.
            using (var down=PointerDownEvent.GetPooled(new Event { type=EventType.MouseDown,button=0,mousePosition=center })) picked.SendEvent(down);
            using (var up=PointerUpEvent.GetPooled(new Event { type=EventType.MouseUp,button=0,mousePosition=center })) picked.SendEvent(up);
            foreach (var step in Tap(new Vector2(center.x*scale,uiTarget.height-center.y*scale))) yield return step;
            Assert.That(host.World.CharacterOrderQuery.IsDrafted(resident), Is.True, "Tile click must issue only once and not select the map behind it.");
            Assert.That(root.Q<Label>("status").text, Is.Empty);

            var target=new CellCoord((int)position.x+3,(int)position.y);
            foreach (var step in Tap(At(target),MouseButton.Right)) yield return step;
            Assert.That(root.Q("directed-menu").ClassListContains("directed-hidden"), Is.False);
            click("directed-order-0");
            for (int i=0;i<8;i++) yield return null;
            Assert.That(host.World.CharacterOrderQuery.TryRead(resident,out var order) && order.CanCancel, Is.True);
            Assert.That(root.Q("directed-command-cancel").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<Label>("status").text, Is.Empty);
            SaveDemoGame("demo-selected-commands.png");
            click("directed-command-cancel");
            Assert.That(host.World.CharacterOrderQuery.TryRead(resident,out order) && order.CanCancel, Is.False);
            Assert.That(root.Q<Label>("status").text, Is.Empty);
            click("directed-draft");

            click("orders-open");
            for (int i=0;i<8;i++) yield return null;
            Assert.That(root.Q("orders-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<Button>("orders-direct").enabledSelf, Is.True);
            var ground=host.World.Construction.Ground;
            var first=target; var second=new CellCoord(target.X+2,target.Y);
            Assert.That(ground.TryAddNode(first,"wood",5), Is.True);
            Assert.That(ground.TryAddNode(second,"stone",7), Is.True);
            click("orders-log");
            foreach (var step in Tap(At(first))) yield return step;
            Assert.That(ground.TryReadNode(first,out var node) && node.OrderedUnits==5, Is.True);
            foreach (var step in Tap(At(first))) yield return step;
            Assert.That(ground.TryReadNode(first,out node) && node.OrderedUnits==5, Is.True, "Repeated designation must not duplicate work.");
            foreach (var step in Tap(At(second))) yield return step;
            Assert.That(ground.TryReadNode(second,out node) && node.OrderedUnits==0, Is.True, "Wrong resource tool must not designate it.");
            Assert.That(root.Q<Label>("status").text, Is.Not.Empty);
            click("orders-gather");
            foreach (var step in Tap(At(second))) yield return step;
            Assert.That(ground.TryReadNode(second,out node) && node.OrderedUnits==7, Is.True);
            Assert.That(root.Q<Label>("status").text, Is.Empty, "Success must clear the previous error without a confirmation message.");
            SaveDemoGame("demo-work-commands.png");
            click("orders-direct");
            foreach (var step in Tap(At(target))) yield return step;
            Assert.That(root.Q("directed-menu").ClassListContains("directed-hidden"), Is.False, "Priority tile must open the existing object command menu.");
            click("orders-open");
            Assert.That(root.Q("directed-menu").ClassListContains("directed-hidden"), Is.True);
            click("orders-open"); click("orders-cancel");
            CellCoord? site=null;
            for (int y=0;y<host.World.Grid.Height && !site.HasValue;y++)
                for (int x=0;x<host.World.Grid.Width && !site.HasValue;x++)
                {
                    var cell=new CellCoord(x,y); var point=At(cell);
                    if (point.x<uiTarget.width*.25f || point.x>uiTarget.width*.75f || point.y<uiTarget.height*.4f || point.y>uiTarget.height*.8f) continue;
                    if (host.World.Construction.TryStart("hud-cancel-site","bed",cell,0,out _)) site=cell;
                }
            Assert.That(site.HasValue, Is.True, "Fixture needs a visible buildable cell.");
            foreach (var step in Tap(At(site.Value))) yield return step;
            Assert.That(host.World.Construction.SiteSnapshots.Any(s=>s.Id=="hud-cancel-site"), Is.False);
            Assert.That(root.Q<Label>("status").text, Is.Empty);
            click("orders-open");
            Assert.That(host.World.Construction.TryStart("hud-selected-cancel","bed",site.Value,0,out _), Is.True);
            foreach (var step in Tap(At(site.Value))) yield return step;
            Assert.That(root.Q<Button>("facility-cancel").parent.name, Is.EqualTo("facility-command-buttons"));
            Assert.That(root.Q<Button>("facility-cancel").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            SaveDemoGame("demo-facility-commands.png");
            click("facility-cancel");
            Assert.That(host.World.Construction.SiteSnapshots.Any(s=>s.Id=="hud-selected-cancel"), Is.False);
            Assert.That(root.Q("orders-panel").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            click("colonist-"+resident);
            for (int i=0;i<8;i++) yield return null;
            File.WriteAllText(EvidencePath("command-bars.txt"), "PASS selected tile actual pointer click, draft and cancel, existing right-click and priority menu, two resource types, duplicate/wrong-source rejection and construction cancellation.\n");
        }
        private static void BindDemoCapture(UIDocument document, int width = 2560, int height = 1440)
        {
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(width, height, 24); uiTarget.Create(); capturedPanel.targetTexture = uiTarget;
        }
        private static void ReleaseDemoCapture()
        {
            ReleaseGameFrames();
            if (capturedPanel != null) capturedPanel.targetTexture = previousUiTarget;
            capturedPanel = null;
            if (uiTarget != null) { uiTarget.Release(); Object.DestroyImmediate(uiTarget); uiTarget = null; }
        }
        private static void SaveDemoUi(string file)
        { ClearDemoUiTarget(); RenderOffscreenPanels(); WriteDemoTexture(uiTarget, file); }
        private static void ClearDemoUiTarget()
        {
            var previous = RenderTexture.active;
            try { RenderTexture.active = uiTarget; GL.Clear(true, true, Color.clear); }
            finally { RenderTexture.active = previous; }
        }
        // Reuse the camera target and readback buffers for an entire sequence at the same resolution.
        private static RenderTexture frameTarget;
        private static Texture2D frameScene, frameHud;

        private static void ReleaseGameFrames()
        {
            if (frameTarget) { frameTarget.Release(); Object.DestroyImmediate(frameTarget); }
            if (frameScene) Object.DestroyImmediate(frameScene);
            if (frameHud) Object.DestroyImmediate(frameHud);
            frameTarget = null; frameScene = frameHud = null;
        }

        private static void SaveDemoGame(string file, bool includeHud = true)
        {
            int width = uiTarget.width, height = uiTarget.height;
            if (!frameTarget || frameTarget.width != width || frameTarget.height != height)
            {
                ReleaseGameFrames();
                frameTarget = new RenderTexture(width, height, 24); frameTarget.Create();
                frameScene = new Texture2D(width, height, TextureFormat.RGBA32, false);
                frameHud = new Texture2D(width, height, TextureFormat.RGBA32, false);
            }
            var previous = host.WorldCamera.targetTexture;
            var old = RenderTexture.active;
            try
            {
                host.WorldCamera.targetTexture = frameTarget;
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                    new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = frameTarget });
                ClearDemoUiTarget(); RenderOffscreenPanels();
                var bounds = new Rect(0, 0, width, height);
                RenderTexture.active = frameTarget; frameScene.ReadPixels(bounds, 0, 0, false);
                if (!includeHud) { File.WriteAllBytes(EvidencePath(file), frameScene.EncodeToPNG()); return; }
                RenderTexture.active = uiTarget; frameHud.ReadPixels(bounds, 0, 0, false);
                var pixels = frameScene.GetPixelData<Color32>(0);
                var overlay = frameHud.GetPixelData<Color32>(0);
                for (int i = 0; i < pixels.Length; i++)
                {
                    var hud = overlay[i];
                    if (hud.a != 0) pixels[i] = Color.Lerp(pixels[i], hud, hud.a / 255f);
                }
                File.WriteAllBytes(EvidencePath(file), frameScene.EncodeToPNG());
            }
            finally { RenderTexture.active = old; host.WorldCamera.targetTexture = previous; }
        }
        private static void WriteDemoTexture(RenderTexture target, string file)
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); pixels.Apply(); File.WriteAllBytes(EvidencePath(file), pixels.EncodeToPNG()); }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(pixels); }
        }
    }
}
