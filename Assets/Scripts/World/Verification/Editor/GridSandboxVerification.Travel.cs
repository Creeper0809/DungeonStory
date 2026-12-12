using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool TravelOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TRAVEL") == "1";
        private static IEnumerable CaptureTravel()
        {
            var tests = new TravelPartyContractTests();
            var encounterTests = new WorldEncounterContractTests();
            var battlefieldTests = new BattlefieldContractTests();
            var sightings = new PartySightingContractTests();
            var captivity = new TravelCaptivityContractTests();
            var victories = new FieldBattleVictoryContractTests();
            var results = new List<string>();
            foreach (var check in new Action[] {
                tests.DistinctRoutesArriveAndRedirectWithoutRequiringHome,
                tests.SmallStepsCompleteTheRouteWithoutStallingAtRoundedZero,
                tests.MemberAlreadyTravellingRejectsSecondPartyWithoutChangingOriginal,
                tests.HoldStopsBothPartiesRejectsForeignTokenAndResumesAfterRelease,
                tests.RestorePreservesLogicalCellsMembersDestinationsAndHolds,
                tests.DuplicateSavedMemberIsRejectedWithoutReplacingLiveState,
                tests.ZeroMovementOfInjuredMemberStopsPartyUntilRecovery,
                encounterTests.OpposingTrafficMeetsOnTheEdgeAndPassingDoesNotFightOrRepeat,
                encounterTests.ObservationHasDirectionAndDoesNotHoldDistantParties,
                encounterTests.RetreatResumesBothAndRedirectsOnlyTheChoosingParty,
                encounterTests.ChoosingContactRestoresWithoutRecreatingOrResolvingIt,
                encounterTests.RunningActionResumesByOperationIdAndCompletesOnce,
                encounterTests.WrongHeldPartiesRejectRestoreWithoutReplacingLiveEncounter,
                battlefieldTests.WalkerUsesWalkingRateAndClosedDoorBlocksUntilOpened,
                battlefieldTests.StrikeCadenceAndSeedContinueFromSavedProgress,
                battlefieldTests.DuplicateActorBeginRejectsAtomicallyAndExistingBattleContinues,
                battlefieldTests.WithdrawalCompletesOnlyAfterReachingActualEntry,
                battlefieldTests.JsonRestoreDoesNotReplayHitsAndResumesAttackCadence,
                battlefieldTests.DuplicateSavedMemberRejectsWithoutReplacingLiveBattle,
                battlefieldTests.CompletedFieldKeepsItsJournalLocationAfterAcknowledgementAndRestore,
                WorldTravelMissionTests.CaravanTravelsParksAndCancelsWithoutRecreatingItsPeopleOrTerms,
                WorldTravelMissionTests.CancelBeforeArrivalReturnsTheSameGroupAndReleasesItsMembership,
                WorldTravelMissionTests.CancelUnhandedShipmentPreservesCargoAndQuotesDuringReturnSave,
                WorldTravelMissionTests.RaidMarchReloadAndSequentialAdmissionPreserveTheOriginalBodies,
                WorldTravelBattleTests.Verify,
                captivity.CapturedOriginalMembersFollowWinnerAndContinueAfterVersionThreeJsonRestore,
                captivity.FinishedCaptorSettlesCaptivesAndReceiptRemovesOnlyAcceptedMembers,
                captivity.MissingOrCyclicSavedCaptorRejectsWithoutReplacingLiveEscort,
                captivity.FriendlyRescueFlattensFollowersAndCapturesDefeatedCarrier,
                victories.AllOpponentsDownProducesWinnerIncludingFailedWithdrawal,
                victories.AnySuccessfulExitPreventsCaptureVictoryEvenWhenOtherRetreatersFall,
                victories.VictoryRoundtripPreservesResultAndLegacyCompletionReconstructsIt,
                WorldTravelCaptureTests.WinningResidentsBringTheSameWoundedRaidersHomeAndAdmitOnce,
                WorldTravelCaptureTests.LosingResidentsRemainAwayWhileEnemyCarriesThemAndOtherCrewCanDepart,
                WorldTravelCaptureTests.CapturedReturningEscortKeepsItsPrisonerClaimAndAnotherCrewCannotCollectIt,
                GuardLifeTests.PatrollerEatsReturnsToDutyAndReturnsInCustodyWithTheSameInjuries,
                ExpeditionActorParityTests.AwayNeedsAdvanceOnceAcrossReloadAndReturn,
                WorldTravelTradeTests.FieldTradeUsesActualBagCapacityAndReloadDoesNotRepeatPayment,
                CaravanTradeTests.PartialShipmentSettlesOnceAndPurchasedOreReachesStorage,
                sightings.LatestSightingReplacesPartyRejectsOlderReportAndPreservesReadOnlySnapshots,
                sightings.TimeKeepsExpiredLastKnownCellWithoutInventingUnobservedParties,
                sightings.JsonRoundtripAndVersionOneRestoreWorkAndInvalidPartiesRejectAtomically })
            {
                try { check(); results.Add("PASS " + check.Method.Name); }
                catch (Exception error) { results.Add("FAIL " + check.Method.Name + " " + error); }
            }
            File.WriteAllLines(EvidencePath("travel-contracts.txt"), results);
            Assert.That(results.TrueForAll(r => r.StartsWith("PASS ")), Is.True, string.Join("\n", results));
            foreach (var step in CaptureHexWorld()) yield return step;
            foreach (var step in CaptureTravelVisual()) yield return step;
        }
    }
}
