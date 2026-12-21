using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void InstallAndVerifyCombatComposition()
        {
            RequireBatch();
            CombatCompositionAuthoring.InstallDemo();
            VerifyCombatCompositionContracts();
            VerifyCombatCompositionContent();
        }
        public static void RepairAndVerifyCombatOperatingContent()
        {
            RequireBatch();
            HygieneContentAuthoring.ReconnectCurrentRoutines();
            VerifyOverfittingContracts(EvidencePath("combat-operating-hygiene-contracts.txt"),
                new[] { typeof(HygieneRegressionContractTests) });
        }
        public static void VerifyRuneCircuitContracts()
        {
            RequireBatch();
            VerifyOverfittingContracts(EvidencePath("rune-circuit-contracts.txt"), new[]
            {
                typeof(RuneCircuitContractTests),
                typeof(CombatReactionContractTests),
                typeof(CombatGasConsumptionContractTests),
                typeof(DungeonStory.World.ContractTests.CombatBodyStatusContractTests),
                typeof(TrapCombatRotationContractTests),
                typeof(TrapdoorRearmContractTests),
                typeof(WeaponUseMigrationTests),
                typeof(ProjectileShieldContractTests),
                typeof(FortRecruitmentTests),
                typeof(ObservedRaidRiskContractTests),
                typeof(HostileCaptureContractTests),
                typeof(TravelCaptivityContractTests),
                typeof(BoundaryBreachRaidContractTests),
                typeof(HorizontalOpeningContractTests),
                typeof(ForcedMotionContractTests),
                typeof(SiegeWorksContractTests),
                typeof(SiegeRoutePlanningContractTests),
                typeof(SiegeTerrainPassageContractTests),
                typeof(SiegeStructureCombatContractTests),
                typeof(SurfaceIceContractTests),
                typeof(CombatSurfaceIceContractTests),
                typeof(RaidRosterContractTests),
                typeof(RaidProvisionContractTests),
                typeof(CampaignAwarenessContractTests)
            });
            File.WriteAllText(EvidencePath("rune-circuit-contracts-result.txt"),
                "PASS: public rune circuit contracts (34 cases) and combat/trap/weapon/raid/siege regression suite.\n");
        }

        public static void VerifyCombatCompositionContracts()
        {
            RequireBatch();
            VerifyOverfittingContracts(EvidencePath("combat-composition-contracts.txt"), new[]
            {
                typeof(CombatReactionContractTests),
                typeof(CombatGasConsumptionContractTests),
                typeof(ProjectileShieldContractTests), typeof(TrapCombatRotationContractTests), typeof(FortRecruitmentTests),
                typeof(RaidSupplyWorldContractTests),
                typeof(RaidAmmunitionWorldContractTests),
                typeof(ObservedRaidRiskContractTests),typeof(SurfaceIceContractTests),typeof(CombatSurfaceIceContractTests),
                typeof(DungeonStory.World.ContractTests.CombatBodyStatusContractTests),
                typeof(RaidRosterContractTests), typeof(RaidProvisionContractTests), typeof(CampaignAwarenessContractTests), typeof(HorizontalOpeningContractTests),
                typeof(ForcedMotionContractTests), typeof(SiegeWorksContractTests),typeof(SiegeRecoveryContractTests), typeof(TrapdoorRearmContractTests), typeof(WeaponUseMigrationTests),
                typeof(SiegeRoutePlanningContractTests), typeof(SiegeTerrainPassageContractTests), typeof(SiegeStructureCombatContractTests),
                typeof(BoundaryBreachRaidContractTests), typeof(HostileCaptureContractTests), typeof(TravelCaptivityContractTests),
                typeof(RuneCircuitContractTests)
            });
            foreach(bool descending in new[]{false,true})
            {
                new ReviewDefenseTransitionTests().RemovedLongClimbHandsTheActualRaidBodyToSavedGravity(descending);
                new CustomerExperienceContractTests().RemovedCustomerClimbPreservesCurrentPositionAcrossRestore(descending);
            }
            File.WriteAllText(EvidencePath("removed-traversal-contracts.txt"),"PASS: raider and customer ascending/descending link removal preserves actual position through save/restore (4 public cases).\n");
            foreach(var terminal in new[]{DungeonStory.World.Industry.SiegeFailureAction.WaitForChange,DungeonStory.World.Industry.SiegeFailureAction.Retreat})
                new ReviewDefenseTransitionTests().SiegeFailureRetainsItsReasonAndUsesTheAuthoredTerminalAction(terminal);
            File.WriteAllText(EvidencePath("siege-failure-contracts.txt"),"PASS: authored wait/resume and retreat preserve rejection reason and use the existing raid behavior (2 public cases).\n");
            File.WriteAllText(EvidencePath("combat-contracts-result.txt"),
                "PASS: public combat reaction, body state, mixed roster, horizontal opening, forced motion and siege construction contracts.\n");
        }

        public static void VerifyCombatCompositionContent()
        {
            RequireBatch();
            const string actor = "combat-content-witness";
            var original = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(original, Is.Not.Null);
            var catalog = Object.Instantiate(original);
            CombatReactionCatalogSO reactions = null;
            CombatReactionSO extra = null;
            CombatStatusEffectSO extraEffect = null;
            CombatStatusConditionSO extraCondition = null;
            try
            {
                using (var edit = new SerializedObject(catalog))
                {
                    var source = edit.FindProperty("combatReactions").objectReferenceValue as CombatReactionCatalogSO;
                    Assert.That(source, Is.Not.Null);
                    reactions = Object.Instantiate(source);
                    edit.FindProperty("combatReactions").objectReferenceValue = reactions;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                string corrosion = AssetDatabase.LoadAssetAtPath<CombatStatusSO>(CombatCompositionAuthoring.Root + "States/corrosion.asset").Tag.Key;
                string freeze = AssetDatabase.LoadAssetAtPath<CombatStatusSO>(CombatCompositionAuthoring.Root + "States/freeze.asset").Tag.Key;
                var baseline = CreateCombatContentWorld(catalog, actor);
                Assert.That(baseline.Bodies.TryAddCombatStatus(actor, corrosion, 2, actor), Is.True);
                Assert.That(baseline.Bodies.ReadCombatStatus(actor, corrosion), Is.EqualTo(2));
                Assert.That(baseline.Bodies.ReadCombatStatus(actor, freeze), Is.Zero);

                extra = ScriptableObject.CreateInstance<CombatReactionSO>();
                extraEffect = ScriptableObject.CreateInstance<CombatStatusEffectSO>();
                extraCondition = ScriptableObject.CreateInstance<CombatStatusConditionSO>();
                var corrosionDefinition = AssetDatabase.LoadAssetAtPath<CombatStatusSO>(CombatCompositionAuthoring.Root + "States/corrosion.asset");
                var freezeDefinition = AssetDatabase.LoadAssetAtPath<CombatStatusSO>(CombatCompositionAuthoring.Root + "States/freeze.asset");
                using (var edit = new SerializedObject(extraEffect))
                {
                    edit.FindProperty("status").objectReferenceValue = freezeDefinition;
                    edit.FindProperty("amount").FindPropertyRelative("constant").doubleValue = 1;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(extraCondition))
                {
                    edit.FindProperty("status").objectReferenceValue = corrosionDefinition;
                    edit.FindProperty("minimum").doubleValue = 2;
                    edit.FindProperty("maximum").doubleValue = 10;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(extra))
                {
                    edit.FindProperty("id").stringValue = "combat-reaction:additional-frost-fracture";
                    edit.FindProperty("eventKind").intValue = (int)CombatEventKind.StatusApplied;
                    edit.FindProperty("eventTag").objectReferenceValue = corrosionDefinition.Tag;
                    edit.FindProperty("priority").intValue = 80;
                    var conditions = edit.FindProperty("conditions"); conditions.arraySize = 1;
                    conditions.GetArrayElementAtIndex(0).objectReferenceValue = extraCondition;
                    var effects = edit.FindProperty("effects"); effects.arraySize = 1;
                    effects.GetArrayElementAtIndex(0).objectReferenceValue = extraEffect;
                    var costs = edit.FindProperty("costs"); costs.arraySize = 1;
                    costs.GetArrayElementAtIndex(0).FindPropertyRelative("status").objectReferenceValue = corrosionDefinition;
                    costs.GetArrayElementAtIndex(0).FindPropertyRelative("amount").doubleValue = 1;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(extra, Is.Not.Null);
                using (var edit = new SerializedObject(reactions))
                {
                    var list = edit.FindProperty("reactions"); int index = list.arraySize++;
                    list.GetArrayElementAtIndex(index).objectReferenceValue = extra;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var composed = CreateCombatContentWorld(catalog, actor);
                Assert.That(composed.Bodies.TryAddCombatStatus(actor, corrosion, 2, actor), Is.True);
                Assert.That(composed.Bodies.ReadCombatStatus(actor, corrosion), Is.EqualTo(1), "New SO reaction consumes the existing status authority.");
                Assert.That(composed.Bodies.ReadCombatStatus(actor, freeze), Is.EqualTo(1), "New SO reaction applies without new runtime code.");
                Assert.That(composed.Bodies.TryApplyCombatControl(actor, CombatControl.Flee, new CellCoord(4, 1), 3), Is.True);
                double factor = composed.Bodies.ReadCombatFactor(actor, CombatFactor.Movement);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(composed)));
                File.WriteAllText(EvidencePath("combat-content-save.json"), JsonUtility.ToJson(saved, true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, composed, out var loaded, out var reason), Is.True, reason);
                Assert.That(loaded.Bodies.ReadCombatStatus(actor, corrosion), Is.EqualTo(1), "Restore must not replay reactions.");
                Assert.That(loaded.Bodies.ReadCombatStatus(actor, freeze), Is.EqualTo(1));
                Assert.That(loaded.Bodies.ReadCombatFactor(actor, CombatFactor.Movement), Is.EqualTo(factor));
                Assert.That(loaded.Bodies.TryReadCombatControl(actor, out var control), Is.True);
                Assert.That(control.Remaining, Is.EqualTo(3));
                for (int i = 0; i < 100; i++) loaded.Tick(.1, new EnvironmentStepInputs(20, 70));
                Assert.That(loaded.Bodies.ReadCombatStatus(actor, corrosion), Is.Zero);
                Assert.That(loaded.Bodies.ReadCombatStatus(actor, freeze), Is.Zero);
                Assert.That(loaded.Bodies.TryReadCombatControl(actor, out _), Is.False);
                File.WriteAllText(EvidencePath("combat-content-result.txt"),
                    "PASS: actual Demo catalog compiles; adding one existing reaction SO changes real body status consumption/output; JSON save restores without replay; status/control expire through normal world ticks.\n");
            }
            finally
            {
                if (reactions) Object.DestroyImmediate(reactions);
                if (extra) Object.DestroyImmediate(extra);
                if (extraEffect) Object.DestroyImmediate(extraEffect);
                if (extraCondition) Object.DestroyImmediate(extraCondition);
                Object.DestroyImmediate(catalog);
            }
        }

        private static GridWorld CreateCombatContentWorld(WorldContentCatalogSO catalog, string actor)
        {
            const int width = 16, height = 8;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground, y == 0 ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: y == 0);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var floors = new List<BoundaryEdit>();
            for (int x = 0; x < width; x++) floors.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            Assert.That(world.TryChangeBoundaries(floors, out _, out _), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(6, 1), 8, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(42, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            return world;
        }
    }
}
