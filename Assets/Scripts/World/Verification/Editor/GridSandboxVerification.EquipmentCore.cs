using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyEquipmentCoreForBatch()
        {
            try
            {
                WorldEquipmentAssetSetup.EnsureAssets();
                var inventory = new IndividualInventoryTests(); var equipment = new EquipmentLoadoutTests();
                var battle = new EquipmentBattleTests();
                var checks = new Action[]
                {
                    inventory.Reserve_SameIdentityRejectsSecondOwner_ReleasePreservesPhysicalItem,
                    inventory.Create_IndividualAndCountedItemsShareMassBudget,
                    inventory.ReserveInbound_LastMassSpaceIsExclusive_ReleaseRestoresSpaceWithoutMovingItem,
                    inventory.Transfer_ClaimMovesOnlySelectedLongsword_AndRetainsIdentityAndCondition,
                    inventory.Restore_CapturedReservationResumes_AndTransfersSamePhysicalItem,
                    inventory.Restore_InvalidLaterRecordRejectsBatch_WithoutPhysicalItemsOrInboundHolds,
                    inventory.Production_PublishesOnlyTheCompletedMixedBatch_WithDistinctPhysicalOutputs,
                    equipment.Clothing_DistinctLayersOverlap_SameLayerRejectsAnotherItem,
                    equipment.PlayerCommands_RecheckControlWithoutChangingItems_InitialNpcOutfitUsesLifecyclePort,
                    () => equipment.CarryingLimit_UsesTheSameBodyFactorForPlanningReservationAndPickup(.5, false),
                    () => equipment.CarryingLimit_UsesTheSameBodyFactorForPlanningReservationAndPickup(2, true),
                    equipment.CarryingLimit_DropAfterReservationRejectsPickup_AndCancellationReleasesTheClaim,
                    equipment.TwoHandedWeapon_ClaimsBothHands_RejectsWeaponOnDifferentLayer,
                    () => equipment.CancelEquip_BeforeOrAfterCollection_PreservesItemAtCurrentLocation(false),
                    () => equipment.CancelEquip_BeforeOrAfterCollection_PreservesItemAtCurrentLocation(true),
                    equipment.AdvanceWear_AttachmentLostAfterCollection_RejectsCompletionWithoutLog,
                    equipment.Restore_EquippedAndPendingItemsKeepIdentity_CompletionLogsOnce,
                    equipment.Armor_CoveredTorsoReducesInjuryAndWears_UncoveredHandDoesNot,
                    equipment.Configure_InvalidLaterDefinitionDoesNotPublishOrRetainEarlierDefinitions,
                    () => equipment.Restore_MalformedLaterEntryRejectsWholeCheckpoint_WithoutPartialLoadout("duplicate-instance"),
                    () => equipment.Restore_MalformedLaterEntryRejectsWholeCheckpoint_WithoutPartialLoadout("invalid-equipped-row"),
                    () => equipment.Restore_MalformedLaterEntryRejectsWholeCheckpoint_WithoutPartialLoadout("invalid-work-row"),
                    () => equipment.Restore_MalformedLaterEntryRejectsWholeCheckpoint_WithoutPartialLoadout("conflicting-layer"),
                    AuditCoreRulesTests.InvalidEquipmentDoesNotPartiallyEquipTheCharacter,
                    EquipmentWorldTests.WorldTick_WalksToSharedStockCollectsAndEquips_RejectsCompetingOwnerAndSameClothingLayer,
                    EquipmentWorldTests.LegacyEquipment_MigratesToOnePhysicalItem_AndPreservesUnusableWeaponAsCargo,
                    EquipmentWorldTests.WornResident_DepartsReloadsAndReturns_WithTheSamePhysicalOutfit,
                    () => EquipmentWorldTests.Replacement_AfterPickupAndJsonRestore_CancelsOrFinishesWithoutLosingEitherItem(false),
                    () => EquipmentWorldTests.Replacement_AfterPickupAndJsonRestore_CancelsOrFinishesWithoutLosingEitherItem(true),
                    CaptivityContractTests.HeldRaiderWorksAndVoluntarilyConvertsAcrossReload,
                    ExpeditionContractTests.ScoutsOpenGateAndAnotherCompanyTakesFort,
                    () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(false, false),
                    () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(true, false),
                    () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(false, true),
                    () => EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(true, true),
                    battle.EquippedWeapon_UsesItsDamageAndCadenceAtRange_WithoutMovement,
                    () => battle.EquippedWeapon_OutOfRangeOrBehindWall_DoesNotHit(false),
                    () => battle.EquippedWeapon_OutOfRangeOrBehindWall_DoesNotHit(true),
                    battle.UnequippedCharacter_UsesExistingFieldDamageAndInterval_OnlyAtContact
                };
                var results = new List<string>();
                foreach (var check in checks)
                {
                    try { check(); results.Add("PASS " + check.Method.Name); }
                    catch (Exception error) { results.Add("FAIL " + check.Method.Name + " " + error); }
                }
                File.WriteAllLines(EvidencePath("equipment-core-contracts.txt"), results);
                if (results.Exists(row => row.StartsWith("FAIL "))) throw new InvalidOperationException("Equipment core contracts failed. See equipment-core-contracts.txt.");
                Debug.Log("EQUIPMENT_CORE=PASS " + checks.Length + " public contract cases; equipment SO relationships authored.");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
