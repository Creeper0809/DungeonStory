using System;
using System.IO;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;
namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyQuestTrapContracts()
        {
            RequireBatch();
            var checks = new List<string>();
            {
                var test = new QuestContractTests();
                try { test.SeparateBindings_KeepEventProgressIndependent_AndRestoreDoesNotRecount(); checks.Add("PASS QuestContractTests.SeparateBindings_KeepEventProgressIndependent_AndRestoreDoesNotRecount"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.SeparateBindings_KeepEventProgressIndependent_AndRestoreDoesNotRecount " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.Claim_RechecksCurrentState_AndRetriesOnlyPendingRewardAfterRestore(); checks.Add("PASS QuestContractTests.Claim_RechecksCurrentState_AndRetriesOnlyPendingRewardAfterRestore"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.Claim_RechecksCurrentState_AndRetriesOnlyPendingRewardAfterRestore " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.Reward_ReentrancyAndCaptureAreRejected_AndAmbiguousFailureCannotRetry(); checks.Add("PASS QuestContractTests.Reward_ReentrancyAndCaptureAreRejected_AndAmbiguousFailureCannotRetry"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.Reward_ReentrancyAndCaptureAreRejected_AndAmbiguousFailureCannotRetry " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.InvalidRestore_IsAtomic_AndDeadlineFailsWithoutNewEvents(); checks.Add("PASS QuestContractTests.InvalidRestore_IsAtomic_AndDeadlineFailsWithoutNewEvents"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.InvalidRestore_IsAtomic_AndDeadlineFailsWithoutNewEvents " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.AnyStage_ActivatesNextSubscription_AndTargetRebindResetsOnlyCurrentStage(); checks.Add("PASS QuestContractTests.AnyStage_ActivatesNextSubscription_AndTargetRebindResetsOnlyCurrentStage"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.AnyStage_ActivatesNextSubscription_AndTargetRebindResetsOnlyCurrentStage " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.Revision_ChangesOnlyWhenViewsChange_AndAllEvaluationDoesNotCreateSnapshots(); checks.Add("PASS QuestContractTests.Revision_ChangesOnlyWhenViewsChange_AndAllEvaluationDoesNotCreateSnapshots"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.Revision_ChangesOnlyWhenViewsChange_AndAllEvaluationDoesNotCreateSnapshots " + e); } finally {  }
            }
            {
                var test = new QuestContractTests();
                try { test.TransitionObservers_RunAfterCommit_ContinueAfterErrors_AndDoNotReplayOnRestore(); checks.Add("PASS QuestContractTests.TransitionObservers_RunAfterCommit_ContinueAfterErrors_AndDoNotReplayOnRestore"); }
                catch (Exception e) { checks.Add("FAIL QuestContractTests.TransitionObservers_RunAfterCommit_ContinueAfterErrors_AndDoNotReplayOnRestore " + e); } finally {  }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.Hold_UsesGameTime_ResetsWhenUnmet_AndCompletesOnlyOnce(); checks.Add("PASS QuestAuthoredConditionContractTests.Hold_UsesGameTime_ResetsWhenUnmet_AndCompletesOnlyOnce"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.Hold_UsesGameTime_ResetsWhenUnmet_AndCompletesOnlyOnce " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.Hold_RestoresElapsedTime_WithoutReplayingCompletion(); checks.Add("PASS QuestAuthoredConditionContractTests.Hold_RestoresElapsedTime_WithoutReplayingCompletion"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.Hold_RestoresElapsedTime_WithoutReplayingCompletion " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.AuthoredResidentResearchAndQuestConditions_UseOwnerQueries_AndCycleIsRejected(); checks.Add("PASS QuestAuthoredConditionContractTests.AuthoredResidentResearchAndQuestConditions_UseOwnerQueries_AndCycleIsRejected"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.AuthoredResidentResearchAndQuestConditions_UseOwnerQueries_AndCycleIsRejected " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.TargetBindings_UseActualOwnerType_AndRejectDestroyedTargetWithoutAccepting(); checks.Add("PASS QuestAuthoredConditionContractTests.TargetBindings_UseActualOwnerType_AndRejectDestroyedTargetWithoutAccepting"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.TargetBindings_UseActualOwnerType_AndRejectDestroyedTargetWithoutAccepting " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.CompletedQuestRevision_InvalidatesDependentFailureCondition_WithoutOwnerRevisionChange(); checks.Add("PASS QuestAuthoredConditionContractTests.CompletedQuestRevision_InvalidatesDependentFailureCondition_WithoutOwnerRevisionChange"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.CompletedQuestRevision_InvalidatesDependentFailureCondition_WithoutOwnerRevisionChange " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestAuthoredConditionContractTests();
                try { test.WorldQuestTransitions_RecordResidentJournalOnce_AndRestoreDoesNotReplay(); checks.Add("PASS QuestAuthoredConditionContractTests.WorldQuestTransitions_RecordResidentJournalOnce_AndRestoreDoesNotReplay"); }
                catch (Exception e) { checks.Add("FAIL QuestAuthoredConditionContractTests.WorldQuestTransitions_RecordResidentJournalOnce_AndRestoreDoesNotReplay " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestTargetSlotContractTests();
                try { test.ExplorationAndWarehouseReward_UseIndependentSlots_AndRestoreOnlyUnpaidRewards(); checks.Add("PASS QuestTargetSlotContractTests.ExplorationAndWarehouseReward_UseIndependentSlots_AndRestoreOnlyUnpaidRewards"); }
                catch (Exception e) { checks.Add("FAIL QuestTargetSlotContractTests.ExplorationAndWarehouseReward_UseIndependentSlots_AndRestoreOnlyUnpaidRewards " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestTargetSlotContractTests();
                try { test.FacilityThenSiteStages_PreserveSeparateBindings_ThroughPartialRestore(); checks.Add("PASS QuestTargetSlotContractTests.FacilityThenSiteStages_PreserveSeparateBindings_ThroughPartialRestore"); }
                catch (Exception e) { checks.Add("FAIL QuestTargetSlotContractTests.FacilityThenSiteStages_PreserveSeparateBindings_ThroughPartialRestore " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestTargetSlotContractTests();
                try { test.SlotRebind_PreservesUnrelatedPendingEvents_AndRejectsUnregisteredOrWrongKinds(); checks.Add("PASS QuestTargetSlotContractTests.SlotRebind_PreservesUnrelatedPendingEvents_AndRejectsUnregisteredOrWrongKinds"); }
                catch (Exception e) { checks.Add("FAIL QuestTargetSlotContractTests.SlotRebind_PreservesUnrelatedPendingEvents_AndRejectsUnregisteredOrWrongKinds " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new QuestMoodRewardOwnerContractTests();
                try { test.MoodOwner_AppliesOncePerActiveSource_RestoresAndExpires(); checks.Add("PASS QuestMoodRewardOwnerContractTests.MoodOwner_AppliesOncePerActiveSource_RestoresAndExpires"); }
                catch (Exception e) { checks.Add("FAIL QuestMoodRewardOwnerContractTests.MoodOwner_AppliesOncePerActiveSource_RestoresAndExpires " + e); } finally {  }
            }
            {
                var test = new ResearchUnlockGrantContractTests();
                try { test.ExternalGrant_UnlocksOwnedPermissions_WithoutCompletingResearch_AndIsIdempotent(); checks.Add("PASS ResearchUnlockGrantContractTests.ExternalGrant_UnlocksOwnedPermissions_WithoutCompletingResearch_AndIsIdempotent"); }
                catch (Exception e) { checks.Add("FAIL ResearchUnlockGrantContractTests.ExternalGrant_UnlocksOwnedPermissions_WithoutCompletingResearch_AndIsIdempotent " + e); } finally {  }
            }
            {
                var test = new ResearchUnlockGrantContractTests();
                try { test.Grants_RestoreWithoutDuplicateRewards_AndRejectMalformedSourcesAtomically(); checks.Add("PASS ResearchUnlockGrantContractTests.Grants_RestoreWithoutDuplicateRewards_AndRejectMalformedSourcesAtomically"); }
                catch (Exception e) { checks.Add("FAIL ResearchUnlockGrantContractTests.Grants_RestoreWithoutDuplicateRewards_AndRejectMalformedSourcesAtomically " + e); } finally {  }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.PendingDelivery_ReservesOneActualUnitPerSlot_AndDetachReturnsTheSameStock(); checks.Add("PASS RoomArrangementAttachmentContractTests.PendingDelivery_ReservesOneActualUnitPerSlot_AndDetachReturnsTheSameStock"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.PendingDelivery_ReservesOneActualUnitPerSlot_AndDetachReturnsTheSameStock " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.SaveRestore_RebuildsAttachmentCustody_AndCancellationRestoresUserStockTarget(); checks.Add("PASS RoomArrangementAttachmentContractTests.SaveRestore_RebuildsAttachmentCustody_AndCancellationRestoresUserStockTarget"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.SaveRestore_RebuildsAttachmentCustody_AndCancellationRestoresUserStockTarget " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.ReplacementAndCancel_ReturnOldGoodsWithoutInstallingUndeliveredGoods(); checks.Add("PASS RoomArrangementAttachmentContractTests.ReplacementAndCancel_ReturnOldGoodsWithoutInstallingUndeliveredGoods"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.ReplacementAndCancel_ReturnOldGoodsWithoutInstallingUndeliveredGoods " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.Query_ThirtyTablesWithFifteenMissingDecorations_ReturnsThenAcceptsActualInstalledGoods(); checks.Add("PASS RoomArrangementAttachmentContractTests.Query_ThirtyTablesWithFifteenMissingDecorations_ReturnsThenAcceptsActualInstalledGoods"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.Query_ThirtyTablesWithFifteenMissingDecorations_ReturnsThenAcceptsActualInstalledGoods " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.Query_OverlappingTagsAndDefinitions_NeverAllocateOnePhysicalObjectTwice(); checks.Add("PASS RoomArrangementAttachmentContractTests.Query_OverlappingTagsAndDefinitions_NeverAllocateOnePhysicalObjectTwice"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.Query_OverlappingTagsAndDefinitions_NeverAllocateOnePhysicalObjectTwice " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.Query_RequiresActualAttachmentInSelectedRoom_AndPreservesStructuralSeatsDuringUse(); checks.Add("PASS RoomArrangementAttachmentContractTests.Query_RequiresActualAttachmentInSelectedRoom_AndPreservesStructuralSeatsDuringUse"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.Query_RequiresActualAttachmentInSelectedRoom_AndPreservesStructuralSeatsDuringUse " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new RoomArrangementAttachmentContractTests();
                try { test.Query_RecomputesAnchoredRoomAfterWallMergeAndSplit_WithoutSavingRoomIdentity(); checks.Add("PASS RoomArrangementAttachmentContractTests.Query_RecomputesAnchoredRoomAfterWallMergeAndSplit_WithoutSavingRoomIdentity"); }
                catch (Exception e) { checks.Add("FAIL RoomArrangementAttachmentContractTests.Query_RecomputesAnchoredRoomAfterWallMergeAndSplit_WithoutSavingRoomIdentity " + e); } finally { test.Cleanup(); }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.SharedPreviewDrivesEveryActorAndEmitsHeatOnceFromOneReservedInput(); checks.Add("PASS DefenseTuningContractTests.SharedPreviewDrivesEveryActorAndEmitsHeatOnceFromOneReservedInput"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.SharedPreviewDrivesEveryActorAndEmitsHeatOnceFromOneReservedInput " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.IgnitionRequiresACombustibleTargetAndLetsFireEmitFromItsOwnBurnedFuel(); checks.Add("PASS DefenseTuningContractTests.IgnitionRequiresACombustibleTargetAndLetsFireEmitFromItsOwnBurnedFuel"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.IgnitionRequiresACombustibleTargetAndLetsFireEmitFromItsOwnBurnedFuel " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.PresenceProcessesEveryElapsedRearmWithoutATickShotLimit(); checks.Add("PASS DefenseTuningContractTests.PresenceProcessesEveryElapsedRearmWithoutATickShotLimit"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.PresenceProcessesEveryElapsedRearmWithoutATickShotLimit " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.MissingTargetPreflightFailureAndCompetingReservationNeverConsume(); checks.Add("PASS DefenseTuningContractTests.MissingTargetPreflightFailureAndCompetingReservationNeverConsume"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.MissingTargetPreflightFailureAndCompetingReservationNeverConsume " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.ConfigurationWaitsForPhysicalReadyAndRetainsExistingCooldown(); checks.Add("PASS DefenseTuningContractTests.ConfigurationWaitsForPhysicalReadyAndRetainsExistingCooldown"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.ConfigurationWaitsForPhysicalReadyAndRetainsExistingCooldown " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.EntryRearmAndRestoreNeverReplayTheSavedActivation(); checks.Add("PASS DefenseTuningContractTests.EntryRearmAndRestoreNeverReplayTheSavedActivation"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.EntryRearmAndRestoreNeverReplayTheSavedActivation " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.UnknownPayloadAndWrongPolicyRestoreAreRejected(); checks.Add("PASS DefenseTuningContractTests.UnknownPayloadAndWrongPolicyRestoreAreRejected"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.UnknownPayloadAndWrongPolicyRestoreAreRejected " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.CommittedEffectFailureIsExplicitAndDisarmsWithoutRefundOrReplay(); checks.Add("PASS DefenseTuningContractTests.CommittedEffectFailureIsExplicitAndDisarmsWithoutRefundOrReplay"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.CommittedEffectFailureIsExplicitAndDisarmsWithoutRefundOrReplay " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.MixedActivationPreservesOtherPickupAndTransfersRecoverableStockWithoutCopying(); checks.Add("PASS FacilityDefenseSupplyContractTests.MixedActivationPreservesOtherPickupAndTransfersRecoverableStockWithoutCopying"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.MixedActivationPreservesOtherPickupAndTransfersRecoverableStockWithoutCopying " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.DistinctRecoverableItemsShareOneActivationWithoutSharingReservationOwners(); checks.Add("PASS FacilityDefenseSupplyContractTests.DistinctRecoverableItemsShareOneActivationWithoutSharingReservationOwners"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.DistinctRecoverableItemsShareOneActivationWithoutSharingReservationOwners " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.UnreadyMixedLoadoutDoesNotLeavePartialReusableReservations(); checks.Add("PASS FacilityDefenseSupplyContractTests.UnreadyMixedLoadoutDoesNotLeavePartialReusableReservations"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.UnreadyMixedLoadoutDoesNotLeavePartialReusableReservations " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.RejectedIdentityAndTankCapacityRequestsRetainInstalledProtection(); checks.Add("PASS FacilityDefenseSupplyContractTests.RejectedIdentityAndTankCapacityRequestsRetainInstalledProtection"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.RejectedIdentityAndTankCapacityRequestsRetainInstalledProtection " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.RestoredProtectionPrecedesWorkerClaimsEvenWhenConsumedInputsAreEmpty(); checks.Add("PASS FacilityDefenseSupplyContractTests.RestoredProtectionPrecedesWorkerClaimsEvenWhenConsumedInputsAreEmpty"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.RestoredProtectionPrecedesWorkerClaimsEvenWhenConsumedInputsAreEmpty " + e); } finally {  }
            }
            {
                var test = new FacilityDefenseSupplyContractTests();
                try { test.DefaultTrapLoadoutMustFitItsActualFacilityStorage(); checks.Add("PASS FacilityDefenseSupplyContractTests.DefaultTrapLoadoutMustFitItsActualFacilityStorage"); }
                catch (Exception e) { checks.Add("FAIL FacilityDefenseSupplyContractTests.DefaultTrapLoadoutMustFitItsActualFacilityStorage " + e); } finally {  }
            }
            {
                var test = new DefenseMovementNotificationContractTests();
                try { test.EveryCommittedStepPublishesItsActualCell_WhileCreationAndRestorePublishNoEntry(); checks.Add("PASS DefenseMovementNotificationContractTests.EveryCommittedStepPublishesItsActualCell_WhileCreationAndRestorePublishNoEntry"); }
                catch (Exception e) { checks.Add("FAIL DefenseMovementNotificationContractTests.EveryCommittedStepPublishesItsActualCell_WhileCreationAndRestorePublishNoEntry " + e); } finally {  }
            }
            {
                var test = new DefenseMovementNotificationContractTests();
                try { test.ObserverFailureIsReported_AndOtherConsumersSeeTheCommittedStep(); checks.Add("PASS DefenseMovementNotificationContractTests.ObserverFailureIsReported_AndOtherConsumersSeeTheCommittedStep"); }
                catch (Exception e) { checks.Add("FAIL DefenseMovementNotificationContractTests.ObserverFailureIsReported_AndOtherConsumersSeeTheCommittedStep " + e); } finally {  }
            }
            {
                var test = new DefenseMovementNotificationContractTests();
                try { test.VisitingAndDepartureInvalidatePresenceWithoutInventingMovement(); checks.Add("PASS DefenseMovementNotificationContractTests.VisitingAndDepartureInvalidatePresenceWithoutInventingMovement"); }
                catch (Exception e) { checks.Add("FAIL DefenseMovementNotificationContractTests.VisitingAndDepartureInvalidatePresenceWithoutInventingMovement " + e); } finally {  }
            }
            {
                var test = new DefenseTuningContractTests();
                try { test.JsonRoundTripPreservesUninstalledPendingLoadoutWithoutInventingAnEmptyInstallation(); checks.Add("PASS DefenseTuningContractTests.JsonRoundTripPreservesUninstalledPendingLoadoutWithoutInventingAnEmptyInstallation"); }
                catch (Exception e) { checks.Add("FAIL DefenseTuningContractTests.JsonRoundTripPreservesUninstalledPendingLoadoutWithoutInventingAnEmptyInstallation " + e); }
            }
            File.WriteAllLines(EvidencePath("quest-trap-contracts.txt"), checks);
            foreach (var check in checks) if (check.StartsWith("FAIL ", StringComparison.Ordinal)) throw new InvalidOperationException(check);
            QuestTrapContentAuthoring.EnsureContent();
            TrapTuningContentAuthoring.EnsureContent();
        }
    }
}
