using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyWorldRecoveryContracts()
        {
            RequireBatch();
            VerifyExplorationChunkUpdates();
            VerifyOverfittingContracts(EvidencePath("world-recovery-contracts.txt"), new[]
            {
                typeof(WorldEncounterContractTests), typeof(SewageTreatmentContractTests), typeof(MultiPortDispatchContractTests),
                typeof(MedicalOperationTests), typeof(MedicalRequestContractTests), typeof(OrganMedicalContractTests),
                typeof(CaptiveMedicalRequestContractTests), typeof(EquipmentWorldTests), typeof(DraftedEquipmentWorldContractTests),
                typeof(CharacterAppearanceContractTests), typeof(DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests),
                typeof(WorldContentContractTests), typeof(PipeSortingContractTests), typeof(MultiFluidRecipeContractTests),
                typeof(AutomaticProductionWorldTests), typeof(ResearchUnlockGrantContractTests), typeof(QuestAuthoredConditionContractTests),
                typeof(EnvironmentEmissionTests), typeof(ReviewDefenseTransitionTests), typeof(ObservedRaidRiskContractTests),
                typeof(NavigationCacheTests), typeof(BoundaryBreachRaidContractTests), typeof(BoundaryProfileContractTests)
            });
        }

        private static void VerifyFluidRecipeContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(FluidExchangeReservationTests), typeof(MultiFluidRecipeContractTests), typeof(PipeSortingContractTests),
            typeof(SewageTreatmentContractTests), typeof(RestaurantFluidTests), typeof(ProductionRefillContractTests)
        });

        private static void VerifyPaidInformationContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(PaidInformationWorkTests), typeof(PaidInformationWorldTests),
            typeof(InformationOfficeTests), typeof(ReviewInformationPortTests)
        });

        internal static void VerifyA2PublicContracts(string path)
        {
            var types = new[] { typeof(WorldPublicContractTests), typeof(OperationsAuditTests), typeof(RuntimeAuditTests),
                typeof(ConsumerDemandTests), typeof(FacilityAuthorityTests), typeof(ConstructionAccessTests),
                typeof(ResidentActivityLabelContractTests), typeof(PersonalBedsideContractTests), typeof(LocalWorldFactoryTests), typeof(WorldContentContractTests), typeof(BoundaryConstructionTests) };
            VerifyOverfittingContracts(path, types);
            FacilityVerification.Verify();
            ConstructionVerification.Verify();
            File.AppendAllText(path, "PASS explicit SO content, facility networks, physical construction, reservations and restore regressions.\n");
        }

        internal static void VerifyA3GasContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(RegisteredGasContractTests), typeof(FireSimulationTests), typeof(WeaponUseMigrationTests),
            typeof(WeaponRulesMigrationTests), typeof(ReviewWeaponLifetimeTests), typeof(WeaponGasAuthoringContractTests)
        });

        internal static void VerifyA3SpeciesContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(HostileSpeciesContractTests), typeof(FortRecruitmentTests), typeof(CapitalSupplyTests),
            typeof(GuardDisplacementTests), typeof(ReviewDefenseTransitionTests), typeof(DefenseTuningContractTests),
            typeof(FirstRaidContractTests)
        });

        internal static void VerifyA3GenerationContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(ResourceGenerationContractTests), typeof(DungeonStory.World.Contracts.Tests.TerrainGenerationContractTests),
            typeof(DungeonStory.World.Contracts.Tests.TerrainStartLandContractTests), typeof(NewGameDraftContractTests), typeof(LocalWorldFactoryTests)
        });

        internal static void VerifyA3ObjectiveContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(CampaignGoalCardinalityContractTests), typeof(MultipleMapObjectivesContractTests),
            typeof(HexWorldGenerationTests), typeof(FirstRaidContractTests)
        });

        internal static void VerifyA3GateContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(FortGateCardinalityContractTests), typeof(FortGateAuthoringContractTests), typeof(CampaignGoalCardinalityContractTests),
            typeof(HostileSpeciesContractTests)
        });

        internal static void VerifyExpeditionDefeatContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(TravelSiteCaptureContractTests), typeof(ExpeditionDefeatContractTests), typeof(FortGateCardinalityContractTests)
        });

        internal static void VerifyRegionalWorldContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(RegionalWorldContractTests), typeof(ExpeditionDefeatContractTests), typeof(FortGateCardinalityContractTests),
            typeof(FortGuardPostContractTests), typeof(ExpeditionActorParityTests), typeof(SleepSelectionContractTests),
            typeof(FacilitySeatLayoutContractTests), typeof(FacilityServiceEligibilityTests),
            typeof(GateAndPlunderCompositionTests), typeof(FortRecruitmentTests), typeof(CapitalSupplyTests),
            typeof(GuardDisplacementTests), typeof(WeaponWorldMigrationTests), typeof(InformationGameTests)
        });

        internal static void VerifyWorldSiteContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(WorldSiteCapabilitiesContractTests), typeof(HexWorldGenerationTests), typeof(CampaignGoalCardinalityContractTests),
            typeof(RegionalWorldContractTests), typeof(ExpeditionDefeatContractTests), typeof(NeighborPatronTests)
        });

        internal static void VerifySpeciesSexContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(SpeciesSexContractTests), typeof(CharacterAppearanceContractTests), typeof(PregnancyComplicationContractTests)
        });

        internal static void VerifyCustomActivityContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(CustomsContractTests), typeof(CustomActivityWorldContractTests)
        });

        internal static void VerifyResearchMaterialContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(ResearchContractTests), typeof(ResearchPowerParityTests), typeof(ResearchUnlockGrantContractTests),
            typeof(MultiResearchMaterialsContractTests), typeof(CultivationContractTests), typeof(CultivationIntegrationTests)
        });

        internal static void VerifyBootstrapContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(VerificationBootstrapContractTests)
        });

        private static void VerifyBoundaryMaintenanceContracts(string path)
        {
            var changed=Legacy.LegacyBoundaryDurabilityAuthoring.Apply();
            Assert.That(Legacy.LegacyBoundaryDurabilityAuthoring.Apply(),Is.Empty);
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path),"boundary-durability-migrated-assets.txt"),changed);
            var raiders=Legacy.LegacyInvaderBreachAuthoring.Apply();
            Assert.That(Legacy.LegacyInvaderBreachAuthoring.Apply(),Is.Empty);
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path),"invader-breach-migrated-assets.txt"),raiders);
            VerifyOverfittingContracts(path,new[]{typeof(BoundaryMaintenanceContractTests),typeof(InventoryDefaultsContractTests),
                typeof(BoundaryBreachRaidContractTests),typeof(BoundaryConstructionTests),typeof(BoundaryProfileContractTests),
                typeof(ServiceDoorWorldContractTests),typeof(DungeonAccessContractTests),typeof(WorldEntranceContractTests),
                typeof(DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests)});
        }

        private static void VerifyBoundaryProfileContracts(string path)
        {
            var changed=Legacy.LegacyBoundaryPhysicsAuthoring.Apply();
            Assert.That(Legacy.LegacyBoundaryPhysicsAuthoring.Apply(),Is.Empty);
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path),"boundary-physics-migrated-assets.txt"),changed);
            VerifyOverfittingContracts(path,new[]{typeof(BoundaryProfileContractTests),typeof(BoundaryConstructionTests),
                typeof(ServiceRoomConnectionContractTests),typeof(ServiceDoorWorldContractTests),
                typeof(DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests),typeof(MultiWeaponContractTests)});
            File.AppendAllText(path,"PASS explicit boundary profiles, original construction relationships and unchanged repeated migration; changed="+changed.Length+".\n");
        }

        private static void VerifyMultiWeaponContracts(string path)
        {
            var changed=Legacy.LegacyWeaponHandlingAuthoring.Apply();
            Assert.That(Legacy.LegacyWeaponHandlingAuthoring.Apply(),Is.Empty);
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path),"weapon-handling-migrated-assets.txt"),changed);
            var original=UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WeaponSpecSO>(
                UnityEditor.AssetDatabase.GUIDToAssetPath(UnityEditor.AssetDatabase.FindAssets("t:WeaponSpecSO",new[]{"Assets/Settings/World"}).First()));
            string before=UnityEditor.EditorJsonUtility.ToJson(original);
            var copy=Object.Instantiate(original);
            try
            {
                using var data=new UnityEditor.SerializedObject(copy);
                data.FindProperty("minimumWeaponHoldSeconds").floatValue=2.75f;
                data.FindProperty("weaponSwitchAdvantage").floatValue=.7f;
                data.ApplyModifiedPropertiesWithoutUndo();
                var weapon=copy.CompileWeapon();
                Assert.That(weapon.Handling.MinimumHoldSeconds,Is.EqualTo(2.75));
                Assert.That(weapon.Handling.SwitchAdvantage,Is.EqualTo(.7).Within(1e-6));
                Assert.That(UnityEditor.EditorJsonUtility.ToJson(original),Is.EqualTo(before));
            }
            finally{Object.DestroyImmediate(copy);}
            VerifyOverfittingContracts(path,new[]{typeof(MultiWeaponContractTests),typeof(WeaponUseMigrationTests),
                typeof(EquipmentLoadoutTests),typeof(EquipmentBattleTests),typeof(TacticalControlTests),typeof(CharacterOrdersTests),typeof(BattlefieldContractTests),typeof(MultiWeaponWorldContractTests)});
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path),"weapon-handling-migrated-assets.txt"),changed);
            File.AppendAllText(path,"PASS authored handling inputs and repeated migration unchanged; first changed assets="+changed.Length+".\n");
        }

        private static void VerifyRegisteredWorkContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(RegisteredResidentWorkContractTests), typeof(ServiceDoorWorldContractTests)
        });

        private static IEnumerator CaptureRegisteredWorkBoard(string report)
        {
            var root = host.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
            void Click(string name)
            {
                var button = root.Q<UnityEngine.UIElements.Button>(name);
                Assert.That(button, Is.Not.Null, name);
                using var submit = UnityEngine.UIElements.NavigationSubmitEvent.GetPooled();
                submit.target = button; button.SendEvent(submit);
            }
            Click("work-board-open");
            try
            {
                for (int i = 0; i < 10; i++) yield return null;
                var definitions = host.World.Residents.WorkDefinitions;
                var labels = root.Q("work-head").Query<UnityEngine.UIElements.Label>(className: "work-column").ToList();
                Assert.That(labels.Select(label => label.text), Is.EqualTo(definitions.Select(d => d.DisplayName)));
                Assert.That(root.Q<UnityEngine.UIElements.DropdownField>("work-bulk-kind").choices,
                    Is.EqualTo(definitions.Select(d => d.Id)));
                string actor = host.World.Residents.EnrolledResidents.OrderBy(id => id).First();
                var row = root.Q("work-row-" + actor);
                Assert.That(row, Is.Not.Null);
                int before = host.World.Residents.WorkPriority(actor, DungeonStory.World.Residents.ResidentWorkKinds.Production);
                var cell = row.Q<UnityEngine.UIElements.Button>("work-production");
                Assert.That(cell, Is.Not.Null);
                using (var submit = UnityEngine.UIElements.NavigationSubmitEvent.GetPooled())
                { submit.target = cell; cell.SendEvent(submit); }
                int expected = (before + 1) % (DungeonStory.World.Residents.ResidentWorkKinds.MaximumPriority + 1);
                Assert.That(host.World.Residents.WorkPriority(actor, DungeonStory.World.Residents.ResidentWorkKinds.Production), Is.EqualTo(expected));
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(host.World)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var loaded, out var error), Is.True, error);
                host.ReplaceWorld(loaded, host.Coordinates);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(loaded.Residents.WorkPriority(actor, DungeonStory.World.Residents.ResidentWorkKinds.Production), Is.EqualTo(expected));
                Assert.That(root.Q("work-row-" + actor).Q<UnityEngine.UIElements.Button>("work-production").text,
                    Is.EqualTo(expected == 0 ? "—" : expected.ToString()));
                SaveDemoUi("registered-work-board.png");
                Assert.That(loaded.Residents.TrySetWorkPriority(actor, DungeonStory.World.Residents.ResidentWorkKinds.Production, before), Is.True);
                File.AppendAllText(EvidencePath(report), "PASS actual work board headers/dropdown read runtime definitions, UI command changes priority, JSON world replacement rebuilds rows and preserves the changed value.\n");
            }
            finally { Click("work-board-close"); }
        }

        private static void VerifyBreakdownFollowupContracts(string path)
        {
            var migrated = Legacy.LegacyBreakdownFollowupAuthoring.Apply();
            Assert.That(Legacy.LegacyBreakdownFollowupAuthoring.Apply(), Is.Empty,
                "Repeating the breakdown followup migration must preserve authored references.");
            VerifyOverfittingContracts(path, new[]
            {
                typeof(BreakdownFollowupContractTests), typeof(ResidentBreakdownEpisodeTests),
                typeof(ServiceDoorWorldContractTests)
            });
            File.AppendAllText(path, "PASS explicit breakdown followup references; migration repeated unchanged; first changed assets=" + migrated.Length + ".\n");
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path), "breakdown-followup-migrated-assets.txt"), migrated);
        }

        internal static void VerifyWeaponParameterContracts(string path)
        {
            var migrated = Legacy.LegacyWeaponParameterAuthoring.Apply();
            Assert.That(Legacy.LegacyWeaponParameterAuthoring.Apply(), Is.Empty,
                "Repeating the weapon parameter migration must preserve authored values and bytes.");
            VerifyWeaponParameterSoInputs();
            VerifyOverfittingContracts(path, new[]
            {
                typeof(WeaponRulesMigrationTests), typeof(WeaponUseMigrationTests),
                typeof(WeaponGasAuthoringContractTests), typeof(ReviewWeaponLifetimeTests)
            });
            File.AppendAllText(path, "PASS explicit existing weapon/ammunition parameter authoring, repeated migration unchanged; first changed assets=" + migrated.Length + ".\n");
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(path), "weapon-parameter-migrated-assets.txt"), migrated);
        }

        private static void VerifyWeaponParameterSoInputs()
        {
            var weaponPath = UnityEditor.AssetDatabase.FindAssets("t:WeaponSpecSO", new[] { "Assets/Settings/World" })
                .Select(UnityEditor.AssetDatabase.GUIDToAssetPath).OrderBy(p => p).First();
            var original = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WeaponSpecSO>(weaponPath);
            string before = UnityEditor.EditorJsonUtility.ToJson(original);
            var copy = Object.Instantiate(original);
            try
            {
                using var fields = new UnityEditor.SerializedObject(copy);
                fields.FindProperty("burstRounds").intValue = 7;
                fields.FindProperty("powerCost").doubleValue = 11;
                var ranges = fields.FindProperty("shotgunDamage"); ranges.arraySize = 1;
                ranges.GetArrayElementAtIndex(0).FindPropertyRelative("band").intValue = (int)DungeonStory.World.Combat.WeaponRangeBand.Near;
                ranges.GetArrayElementAtIndex(0).FindPropertyRelative("multiplier").doubleValue = 1.9;
                fields.ApplyModifiedPropertiesWithoutUndo();
                var compiled = copy.CompileWeapon();
                Assert.That(compiled.TraitTuning.BurstRounds, Is.EqualTo(7));
                Assert.That(compiled.TraitTuning.PowerCost, Is.EqualTo(11));
                Assert.That(compiled.TraitTuning.ShotgunDamage.At(DungeonStory.World.Combat.WeaponRangeBand.Near), Is.EqualTo(1.9));
                Assert.That(UnityEditor.EditorJsonUtility.ToJson(original), Is.EqualTo(before));
            }
            finally { Object.DestroyImmediate(copy); }

            var ammoPath = UnityEditor.AssetDatabase.FindAssets("t:AmmunitionSpecSO", new[] { "Assets/Settings/World" })
                .Select(UnityEditor.AssetDatabase.GUIDToAssetPath).OrderBy(p => p).First();
            var ammoOriginal = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.AmmunitionSpecSO>(ammoPath);
            before = UnityEditor.EditorJsonUtility.ToJson(ammoOriginal);
            var ammoCopy = Object.Instantiate(ammoOriginal);
            try
            {
                using var fields = new UnityEditor.SerializedObject(ammoCopy);
                fields.FindProperty("effects").intValue = (int)(DungeonStory.World.Combat.AmmunitionEffects.Scatter | DungeonStory.World.Combat.AmmunitionEffects.ConstructPiercing);
                fields.FindProperty("constructDamage").doubleValue = 2.3;
                var ranges = fields.FindProperty("scatterDamage"); ranges.arraySize = 1;
                ranges.GetArrayElementAtIndex(0).FindPropertyRelative("band").intValue = (int)DungeonStory.World.Combat.WeaponRangeBand.Near;
                ranges.GetArrayElementAtIndex(0).FindPropertyRelative("multiplier").doubleValue = .7;
                fields.ApplyModifiedPropertiesWithoutUndo();
                var compiled = ammoCopy.Compile();
                Assert.That(compiled.DamageAt(DungeonStory.World.Combat.WeaponRangeBand.Near, true), Is.EqualTo(compiled.Damage * .7 * 2.3).Within(1e-10));
                Assert.That(UnityEditor.EditorJsonUtility.ToJson(ammoOriginal), Is.EqualTo(before));
            }
            finally { Object.DestroyImmediate(ammoCopy); }
        }

        internal static void VerifyDispatchPortContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(MultiPortDispatchContractTests), typeof(MaterialTransportTests),
            typeof(PipeSortingContractTests)
        });

        internal static void VerifyMultiCaravanContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(MultiCaravanVisitContractTests), typeof(CaravanTradeTests), typeof(AuditTradeRulesTests),
            typeof(WorldTravelMissionTests), typeof(InformationGameTests), typeof(WorldPreservationContractTests)
        });

        internal static void VerifyFireWorkItemContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(MultiFireWorkItemContractTests), typeof(FireWorldTests), typeof(FireExposureWorldTests), typeof(FireSafetyWorldTests),
            typeof(ResearchContractTests), typeof(CustomerRestContractTests)
        });

        internal static void VerifyMultiLiquidContracts(string path) => VerifyOverfittingContracts(path, new[]
        {
            typeof(LiquidContractTests), typeof(LiquidDisplacementContractTests), typeof(MultiLiquidContractTests),
            typeof(MultiLiquidWorldContractTests), typeof(SurfacePrecipitationContractTests), typeof(NaturalWaterCollectionTests),
            typeof(WaterNavigationContractTests), typeof(FacilityWaterPlacementContractTests), typeof(WaterPlayLiquidContractTests),
            typeof(CustomActivityWorldContractTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.NaturalIntakeSourceTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.NaturalIntakeResidentTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.ResourceSiteContractTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.FacilityNaturalResourceContractTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.StaffedWaterIntakeTests),
            typeof(DungeonStory.Tests.ResourceSitesContracts.DrainageContractTests)
        });

        private static void VerifyOverfittingContracts(string path, System.Type[] types)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REUSE_CONTRACTS") == "1")
            {
                File.WriteAllText(path, "NUnit not rerun in this rendering-only verification; use the preserved contract run results.\n");
                return;
            }
            string selected = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTRACT_TYPE");
            if (!string.IsNullOrEmpty(selected))
            {
                var names = selected.Split(';');
                Assert.That(names.Distinct().Count(), Is.EqualTo(names.Length), "Retry types must be unique.");
                types = types.Where(type => names.Contains(type.FullName)).ToArray();
                Assert.That(types, Has.Length.EqualTo(names.Length), "Every requested retry must name a type from this batch.");
            }
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var results = new OverfittingTestResults(path);
            try
            {
                api.RegisterCallbacks(results);
                api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode, testNames = types.Select(type => type.FullName).ToArray() })
                    { runSynchronously = true });
                Assert.That(results.Final, Is.Not.Null, "Synchronous NUnit run must return its actual result.");
                foreach (var type in types)
                    Assert.That(results.Executed.Any(name => name.StartsWith(type.FullName + ".", System.StringComparison.Ordinal)), Is.True, type.FullName);
                Assert.That(results.Final.FailCount, Is.Zero, results.Final.Message);
                Assert.That(results.Final.SkipCount + results.Final.InconclusiveCount, Is.Zero);
            }
            finally
            {
                api.UnregisterCallbacks(results); Object.DestroyImmediate(api);
                PersonalBedsideContractTests.CleanupContent();
                ContractFacilityContent.Cleanup();
            }
        }

        private sealed class OverfittingTestResults : ICallbacks
        {
            private readonly string path;
            internal readonly List<string> Executed = new();
            internal ITestResultAdaptor Final;
            internal OverfittingTestResults(string path) { this.path = path; File.WriteAllText(path, "Unity EditMode NUnit; real setup/teardown and LogAssert scope.\n"); }
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result)
            {
                if (result.Test.IsSuite) return;
                Executed.Add(result.FullName);
                File.AppendAllText(path, result.ResultState + " " + result.FullName + "\n" +
                    (result.TestStatus == UnityEditor.TestTools.TestRunner.Api.TestStatus.Passed ? "" : result.Message + "\n" + result.StackTrace + "\n"));
            }
            public void RunFinished(ITestResultAdaptor result)
            {
                Final = result;
                File.AppendAllText(path, $"NUNIT passed={result.PassCount} failed={result.FailCount} skipped={result.SkipCount} inconclusive={result.InconclusiveCount}\n");
            }
        }

        private static IEnumerator CaptureOverfittingWorld(bool attachments, string report)
        {
            var coreCell = host.World.Facilities.Snapshots.First(value => value.Definition.CoreCapacity > 0).Cell;
            var comparison = attachments ? InstallA2Attachments() : new Vector2(coreCell.X, coreCell.Y);
            var saved = GridWorldPersistence.Capture(host.World);
            File.WriteAllText(EvidencePath("new-demo.json"), JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out var reason), Is.True, reason);
            host.ReplaceWorld(restored, host.Coordinates);
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VISUAL_METADATA") == "1")
            {
                var equipped = restored.Construction.Workforce.WorkerSnapshots.First(value => restored.EquipmentQuery.ReadLoadout(value.Id).Count > 0);
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyLayerMetadata(restored, equipped.Id, EvidencePath("visual-layer-pixels.txt"));
                var slime = restored.Construction.Workforce.WorkerSnapshots.First(value => restored.Appearance.TryRead(value.Id, out var look) && look.Species == "slime");
                var ordinary = restored.Construction.Workforce.WorkerSnapshots.First(value => restored.Appearance.TryRead(value.Id, out var look) && look.Species != "slime");
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyLiquidMask(restored, slime.Id, ordinary.Id, EvidencePath("visual-liquid-pixels.txt"));
                File.AppendAllText(EvidencePath(report), "PASS actual compositor pixel contracts, authored liquid/clothing masks and ordinary-body exclusion.\n");
            }
            var camera = host.WorldCamera;
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            try
            {
                for (int i = 0; i < 20; i++) yield return null;
                void Capture(string name)
                {
                    var active = RenderTexture.active;
                    try { RenderTexture.active = target; GL.Clear(true, true, Color.black); }
                    finally { RenderTexture.active = active; }
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                    var previous = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false);
                    }
                    finally { RenderTexture.active = previous; }
                    File.WriteAllBytes(EvidencePath(name + ".png"), pixels.EncodeToPNG());
                }
                camera.orthographicSize = 4;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(comparison.x, comparison.y + 1.5f, -10));
                for (int i = 0; i < 10; i++) yield return null;
                if (attachments) Capture("a2-attachment-comparison");
                Capture("new-demo-restored");
                Assert.That(restored.Environment.GasDefinitions.Select(gas => gas.Channel).Distinct().Count(), Is.EqualTo(restored.Environment.GasDefinitions.Count));
                File.AppendAllText(EvidencePath(report), "PASS actual Demo authored gas registrations and full JSON restore, before continuous restored movement.\n");
                var move = CaptureRestoredMovement(Capture, report);
                try { while (move.MoveNext()) yield return move.Current; }
                finally { (move as System.IDisposable)?.Dispose(); }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEFINITION_VISUALS") == "1")
                {
                    var visuals = CaptureDefinitionVisuals(report);
                    try { while (visuals.MoveNext()) yield return visuals.Current; }
                    finally { (visuals as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_LIQUIDS") == "1")
                {
                    var liquids = CaptureMultiLiquidBasin(Capture, report);
                    try { while (liquids.MoveNext()) yield return liquids.Current; }
                    finally { (liquids as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESEARCH_MATERIALS") == "1")
                {
                    var inspector = CaptureResearchMaterialInspector(report);
                    try { while (inspector.MoveNext()) yield return inspector.Current; }
                    finally { (inspector as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRE_ITEMS") == "1")
                {
                    var fire = CaptureFireItemWork(Capture, report);
                    try { while (fire.MoveNext()) yield return fire.Current; }
                    finally { (fire as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_CARAVANS") == "1")
                {
                    var caravans = CaptureMultipleCaravanVisits(Capture, report);
                    try { while (caravans.MoveNext()) yield return caravans.Current; }
                    finally { (caravans as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SERVICE_DOORS") == "1")
                {
                    var serviceDoors = CaptureServiceDoorDining(Capture, report);
                    try { while (serviceDoors.MoveNext()) yield return serviceDoors.Current; }
                    finally { (serviceDoors as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGISTERED_WORK") == "1")
                {
                    var workBoard = CaptureRegisteredWorkBoard(report);
                    try { while (workBoard.MoveNext()) yield return workBoard.Current; }
                    finally { (workBoard as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_WEAPONS") == "1")
                {
                    var weapons = CaptureMultipleWeaponCombat(Capture, report);
                    try { while (weapons.MoveNext()) yield return weapons.Current; }
                    finally { (weapons as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEFINITION_ASSEMBLY") == "1")
                {
                    var controls = CaptureDefinitionAssemblyControls(report);
                    try { while (controls.MoveNext()) yield return controls.Current; }
                    finally { (controls as System.IDisposable)?.Dispose(); }
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_MAINTENANCE") == "1")
                {
                    var breach = CaptureBoundaryBreach(Capture, report);
                    try { while (breach.MoveNext()) yield return breach.Current; }
                    finally { (breach as System.IDisposable)?.Dispose(); }
                    var access=CaptureDungeonAccessWarning(report);
                    try { while(access.MoveNext())yield return access.Current; }
                    finally{(access as System.IDisposable)?.Dispose();}
                }
            }
            finally { Object.DestroyImmediate(pixels); target.Release(); Object.DestroyImmediate(target); }
        }

        private static Vector2 InstallA2Attachments()
        {
            var world = host.World;
            var core = world.Facilities.Snapshots.First(value => value.Definition.CoreCapacity > 0);
            var table = world.Facilities.Definitions.First(value => value.HasDiningService && value.Furnishing?.Slots.Any(slot => slot.Ownership == AttachmentOwnershipScope.Facility) == true);
            var bed = world.Facilities.Definitions.First(value => !value.IsMedicalBed && value.Furnishing?.Slots.Any(slot => slot.Ownership == AttachmentOwnershipScope.AssignedResident) == true);
            CellCoord tableCell = default, bedCell = default; bool found = false;
            for (int distance = 5; distance <= 16 && !found; distance++)
                foreach (int direction in new[] { 1, -1 })
                {
                    var first = new CellCoord(core.Cell.X + direction * distance, core.Cell.Y);
                    var second = new CellCoord(first.X + table.Shape.MaxX + 2, first.Y);
                    if (!world.Grid.CanPlace(new PlacementRequest("a2-table", first, table.Shape), out _) ||
                        !world.Grid.CanPlace(new PlacementRequest("a2-bed", second, bed.Shape), out _) ||
                        !world.Construction.Ground.AllowsPlacement(first, table.Shape) ||
                        !world.Construction.Ground.AllowsPlacement(second, bed.Shape)) continue;
                    tableCell = first; bedCell = second; found = true; break;
                }
            Assert.That(found, Is.True, "The actual seeded starting land needs an empty comparison footprint.");
            int left = tableCell.X - 1, right = bedCell.X + bed.Shape.MaxX + 2, bottom = tableCell.Y;
            Assert.That(world.Facilities.TryPlaceForSetup("a2-table", table.Id, tableCell, 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("a2-bed", bed.Id, bedCell, 0, out reason), Is.True, reason);
            var resident = world.Construction.Workforce.WorkerSnapshots.First().Id;
            Assert.That(world.Residents.TryAssignSleepingPlace(resident, "a2-bed", out reason), Is.True, reason);
            Apply("a2-table", table);
            Apply("a2-bed", bed);
            File.AppendAllText(EvidencePath("a2-contracts.txt"), "Controlled rendered fixture: setup-placed table/bed on generated land, deposited attachment stock, actual owner requests, then full JSON restore. Not resident-built progression.\n");
            return new Vector2((left + right) * .5f, bottom);

            void Apply(string id, FacilityDefinition definition)
            {
                foreach (var slot in definition.Furnishing.Slots)
                {
                    string item = slot.AllowedItems[0];
                    Assert.That(world.Facilities.TryDepositItem(id, item, 1), Is.True, id + "/" + item);
                    bool requested = slot.Ownership == AttachmentOwnershipScope.AssignedResident
                        ? world.Facilities.TryRequestPersonalAttachment(id, resident, slot.Id, item, out reason)
                        : world.Facilities.TryRequestAttachment(id, slot.Id, item, out reason);
                    Assert.That(requested, Is.True, reason);
                    Assert.That(world.Facilities.ReadAttachments(id).Single(value => value.SlotId == slot.Id).AppliedItem, Is.EqualTo(item));
                }
            }
        }
    }
}
