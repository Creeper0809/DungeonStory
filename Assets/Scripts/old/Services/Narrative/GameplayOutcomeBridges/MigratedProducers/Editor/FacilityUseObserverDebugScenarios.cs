#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class MigratedProducerEconomyServiceEntryE2EDebugScenarios
{
    public static void RunFacilityUseObserverBatch()
    {
        VerifyFacilityEffectsException(false);
        VerifyFacilityEffectsException(true);
        Debug.Log("B546_FACILITY_EFFECTS_EXCEPTION=PASS; production-coroutine; partial-pending-save-retry; pre-effect-failure");
        VerifyRoutineHistoryRetention();
        EnvironmentControlExposureOutcomeDebugScenarios.VerifyCapacityTriggeredDamageSummary();
        ServiceSessionOutcomeDebugScenarios.VerifyCancelledReservationFailureRestore();
        Debug.Log("B546_ROUTINE_HISTORY=PASS; recent-20-per-actor; pin-anchor-failure-preserved; same-day; save-restore-replay");
        VerifyFacilityPersonalName();
        Debug.Log("B134_FACILITY_PERSONAL_NAME=PASS");
        Require(FacilityUseExecutionStateDebugScenarios.RunAll(true), "Facility state checks failed.");
        VerifyUseAcknowledgements();
        Debug.Log("B118_FACILITY_ACK_RANGES=PASS");
        VerifyUsePublicationRecovery(false);
        VerifyUsePublicationRecovery(true);
        Debug.Log("B118_FACILITY_JSON_REPLAY=PASS");
        RunFacilityVisitObserverFocused();
        Debug.Log("B118_FACILITY_OBSERVER_BATCH=PASS");
    }

    private static void VerifyRoutineHistoryRetention()
    {
        using var value = new FacilityObservationScenario();
        string actorId = value.visitor.Identity.PersistentId;
        var receipts = new List<CharacterFacilityUseOutcomeReceipt>();
        var ledger = value.Outcomes.Ledger;
        var subject = new GameplayEntityId(MigratedProducerOutcomeIds.CharacterKind, actorId);
        GameplayOutcomeId pinned = default;
        GameplayOutcomeId anchored = default;
        for (int index = 0; index < 27; index++)
        {
            var receipt = value.Receipt();
            Require(value.Commit(receipt).DurablyCommitted, "Routine visit failed.");
            receipts.Add(receipt);
            var snapshot = ledger.CaptureGameplayOutcomes();
            var newest = snapshot.exactOutcomes.OrderBy(row => row.sequence).Last();
            var id = new GameplayOutcomeId(new GameplayOutcomeRunId(snapshot.runId), newest.sequence);
            if (index == 0)
            {
                pinned = id;
                Require(ledger.TrySetPlayerPin(id, subject, true, out string failure), failure);
            }
            else if (index == 1)
            {
                anchored = id;
                Require(ledger.TryAddEvidenceAnchor(id, subject,
                    new NarrativeEvidenceReference("skill", "skill:routine-history-proof"), out string failure), failure);
            }
            Require(snapshot.exactOutcomes.Count == Math.Min(index + 1, 22)
                && snapshot.tombstones.Count == Math.Max(0, index - 21),
                "Acknowledgement did not enforce recent 20 immediately without a pump.");
        }
        var partial = value.Receipt();
        partial.Status = CharacterFacilityUseOutcomeStatus.Partial;
        partial.FailureCode = "service-interrupted";
        Require(value.Commit(partial).DurablyCommitted, "Partial history failed.");
        value.visitor.Identity.SetPersistentId("character:world:routine-second");
        for (int index = 0; index < 10; index++)
            Require(value.Commit(value.Receipt()).DurablyCommitted, "Second actor visit failed.");
        var saved = CopyUseBundle(value.Capture());
        Require(saved.ledger.exactOutcomes.Count == 33 && saved.ledger.tombstones.Count == 5,
            "Routine history did not keep 20 plus protected rows independently for each actor.");
        Require(saved.ledger.exactOutcomes.Any(row => row.sequence == pinned.Sequence)
            && saved.ledger.exactOutcomes.Any(row => row.sequence == anchored.Sequence)
            && saved.ledger.tombstones.All(row => row.sequence >= 3 && row.sequence <= 7), "Retention removed a recent or protected row.");
        ValidateUseBundle(saved, true);
        Require(!value.Commit(receipts[2]).DurablyCommitted
            && JsonUtility.ToJson(saved) == JsonUtility.ToJson(value.Capture()),
            "Deleted routine detail allowed duplicate gameplay effects.");
        using var restored = new FacilityObservationScenario(saved);
        restored.visitor.Identity.SetPersistentId(actorId);
        for (int index = 0; index < 5; index++)
            Require(restored.Commit(restored.Receipt()).DurablyCommitted, "Restored routine visit failed.");
        var final = restored.Capture();
        Require(final.ledger.exactOutcomes.Count == 33 && final.ledger.tombstones.Count == 10,
            "Restored acknowledgement did not retire newly expired details.");
        ValidateUseBundle(final, true);
        ConsolidateRoutineFixture(restored);
        var afterPump = restored.Capture();
        Require(afterPump.ledger.exactOutcomes.Count == final.ledger.exactOutcomes.Count
            && afterPump.ledger.tombstones.Count == final.ledger.tombstones.Count,
            "Day-based consolidation discarded recent ordinary history.");
        VerifyLegacyRoutineHistoryRestore();
    }

    private static void VerifyLegacyRoutineHistoryRestore()
    {
        using var original = new FacilityObservationScenario();
        var subject = new GameplayEntityId(MigratedProducerOutcomeIds.CharacterKind,
            original.visitor.Identity.PersistentId);
        for (int index = 0; index < 25; index++)
        {
            Require(original.Commit(original.Receipt()).DurablyCommitted, "Legacy fixture visit failed.");
            var saved = original.Outcomes.Ledger.CaptureGameplayOutcomes();
            var id = new GameplayOutcomeId(new GameplayOutcomeRunId(saved.runId), saved.nextSequence - 1);
            Require(original.Outcomes.Ledger.TrySetPlayerPin(id, subject, true, out string failure), failure);
        }
        var legacy = CopyUseBundle(original.Capture());
        // Old saves can contain more than 20 unprotected routine rows. Mutable
        // retention metadata is separate from each receipt's immutable payload.
        foreach (var row in legacy.ledger.exactOutcomes)
            foreach (var link in row.subjects)
            {
                link.isPinned = false;
                link.tier = NarrativeMemoryTier.Recent;
            }
        using var restored = new FacilityObservationScenario(legacy);
        var migrated = restored.Capture();
        Require(migrated.ledger.exactOutcomes.Count == 20 && migrated.ledger.tombstones.Count == 5
            && migrated.ledger.exactOutcomes.All(row => row.sequence >= 6),
            "Restore did not trim oversized legacy routine history before gameplay.");
        ValidateUseBundle(migrated, true);
    }

    private static void ConsolidateRoutineFixture(FacilityObservationScenario value)
    {
        var events = new GameEventBus();
        using var pump = new GameplayOutcomeConsolidationRuntime(events,
            value.Outcomes.Ledger, value.Outcomes.Ledger, value.Outcomes.Registry);
        pump.Initialize();
        events.Publish(new OperatingDayStartedEvent(7));
        for (int step = 0; step < 1000 && value.Outcomes.Ledger.PendingJobCount > 0; step++)
            pump.Tick();
        Require(value.Outcomes.Ledger.PendingJobCount == 0, "Routine consolidation did not finish.");
    }

    private static void VerifyFacilityEffectsException(bool afterEffects)
    {
        using var value = new ActualFacilityUseScenario(
            MigratedProducerOutcomeFaultMode.RejectReservation, useRealCharacter: false);
        var originalFailure = new InvalidOperationException("controlled-outcome-page-capacity-deferred");
        if (afterEffects) value.ControlledVisitor.RoomExperienceFailure = originalFailure;
        else value.ControlledVisitor.RecoveryFailure = originalFailure;
        Exception observed = null;
        try { value.RunInteract(); }
        catch (Exception failure) { observed = failure; }
        Require(ReferenceEquals(observed, originalFailure),
            "Facility effects exception was swallowed or replaced: " + observed);
        Require(value.ActiveUses == 0 && value.PendingUses == 1,
            "Failed effects left an active execution or lost the pending receipt.");
        FacilityRuntimeState state = value.CapturedFacilityState;
        Require(state.IsValid(out string error), "Failed facility state cannot be saved: " + error);
        FacilityUseCommitState pending = state.pendingUses.Single();
        Require(pending.outcomeStatus == (int)(afterEffects
                ? CharacterFacilityUseOutcomeStatus.Partial : CharacterFacilityUseOutcomeStatus.Failed)
            && pending.effectsCommitted == afterEffects
            && pending.failureCode == "facility-effects-exception",
            "Failed effects were incorrectly recorded as complete or lost their failure.");
        int recoveryCalls = value.ControlledVisitor.RecoveryCalls;
        int completionCalls = value.ControlledVisitor.UseCompletionCalls;
        Require(completionCalls == (afterEffects ? 1 : 0)
            && value.CompletedUses == (afterEffects ? 1 : 0),
            "Failed effects applied an incorrect number of facility completions.");
        value.RoundTripFacilityState();
        value.AllowCommitAndReconcile();
        value.AllowCommitAndReconcile();
        Require(value.PendingUses == 0 && value.ActiveUses == 0
            && value.ControlledVisitor.RecoveryCalls == recoveryCalls
            && value.ControlledVisitor.UseCompletionCalls == completionCalls
            && value.CompletedUses == (afterEffects ? 1 : 0),
            "Saved partial-use publication replayed effects or failed to retire.");
        value.RoundTripFacilityState();
    }

    private static void VerifyFacilityPersonalName()
    {
        using var value = new FacilityObservationScenario();
        CharacterActor actor = value.visitor;
        CharacterRole role = actor.Identity.Role;
        CharacterType type = actor.Identity.CharacterType;
        actor.Progression.ApplyPreparedIdentity("Leon", "Slime", Array.Empty<int>(),
            actor.Progression.GrowthState.potentialGrade, 134, false, ensureInitialDrafts: false);
        actor.gameObject.name = "슬라임 사장";
        Require(actor.Identity.DisplayName == "Leon" && actor.BuildingDisplayName == "Leon"
            && actor.BuildingVisitor.VisitorSnapshot.DisplayName == "Leon",
            "Facility name slot used the object/template name instead of personal identity.");
        Require(actor.Identity.Role == role && actor.Identity.CharacterType == type,
            "Personal-name presentation changed role or character type.");
        var receipt = value.Receipt();
        Require(value.Commit(receipt).DurablyCommitted, "Named facility visit did not commit.");
        var saved = CopyUseBundle(value.Capture());
        var row = saved.ledger.exactOutcomes.Concat(saved.ledger.outbox).Single();
        Require(row.participants.Single(p => p.entityKindId == "character").displayText == "Leon",
            "Facility observer did not preserve the captured personal name.");
        var evidence = new GameplayOutcomeNarrativeEvidenceQuery(value.Outcomes.Ledger)
            .GetForCharacter(actor.Identity.PersistentId, 1, 0f, false).Single();
        Require(evidence.CanonicalFactText.Contains("Leon")
            && !evidence.CanonicalFactText.Contains("슬라임 사장"),
            "Model evidence projection replaced the personal name with an object/role label.");
        ValidateUseBundle(saved, true);
        actor.gameObject.name = "Changed template";
        Require(!value.Commit(receipt).DurablyCommitted && value.NativeCount == 1,
            "Changing the object label duplicated the original visit.");
    }

    private static void VerifyUseAcknowledgements()
    {
        using var value = new FacilityObservationScenario();
        var receipts = new[] { value.Receipt(), value.Receipt(), value.Receipt() };
        foreach (int index in new[] { 2, 0, 1 })
            Require(value.Commit(receipts[index]).DurablyCommitted, "Out-of-order facility completion failed.");
        var state = value.Facility.FacilityState;
        Require(state.acknowledgedUseRanges.Count == 1 && state.acknowledgedUseRanges[0].first == 1
            && state.acknowledgedUseRanges[0].last == 3 && state.completedUses == 3
            && Mathf.Approximately(state.cleanliness, 95.5f) && value.Notifications == 3, "Completion range or effects repeated.");
        string before = JsonUtility.ToJson(value.Capture());
        Require(!value.Commit(receipts[0]).DurablyCommitted, "Retired facility use was accepted as new.");
        Require(before == JsonUtility.ToJson(value.Capture()) && value.NativeCount == 3 && value.Notifications == 3,
            "Duplicate terminal use changed native/domain state.");
        var saved = value.Capture();
        ValidateUseBundle(saved, true);
        var tampered = CopyUseBundle(saved);
        var json = JObject.Parse(tampered.state);
        json["acknowledgedUseRanges"] = new JArray();
        tampered.state = json.ToString();
        ValidateUseBundle(tampered, false);
        json = JObject.Parse(saved.state);
        json.Remove("acknowledgedUseRanges");
        RejectUse(() => FacilityUseSaveValidation.ValidateJson(json.ToString()));
    }

    private static void VerifyUsePublicationRecovery(bool afterCommit)
    {
        FacilityUseBundle saved;
        using (var original = new FacilityObservationScenario())
        {
            original.Transport.UnknownBefore = !afterCommit;
            original.Transport.UnknownAfter = afterCommit;
            var receipt = original.Receipt();
            int fences = 0;
            original.Transport.DuringPublish = () =>
            {
                RejectUse(() => original.Module.CaptureState());
                RejectUse(() => original.Facility.AllocateFacilityUseOperationSequence());
                RejectUse(() => original.Commit(receipt));
                fences++;
            };
            Require(!original.Commit(receipt).DurablyCommitted && fences == 1, "Unknown ACK was acknowledged or save fence missing.");
            Require(original.Facility.FacilityState.pendingUses.Count == 1 && original.Notifications == 0
                && original.Facility.FacilityState.completedUses == 1 && original.NativeCount == (afterCommit ? 1 : 0),
                "Deferred completion lost effects or fabricated native success.");
            saved = CopyUseBundle(original.Capture());
            ValidateUseBundle(saved, true);
            var changedReceipt = original.Receipt();
            changedReceipt.OperationSequence = receipt.OperationSequence;
            changedReceipt.OperationId = receipt.OperationId;
            changedReceipt.FailureCode = "changed-receipt";
            Require(!original.Commit(changedReceipt).DurablyCommitted, "Conflicting pending payload accepted.");
        }
        if (afterCommit)
        {
            var tampered = CopyUseBundle(saved);
            var state = JsonUtility.FromJson<FacilityRuntimeState>(tampered.state);
            state.pendingUses[0].healthAfter += 1f;
            tampered.state = JsonUtility.ToJson(state);
            ValidateUseBundle(tampered, false);
        }
        {
            var tampered = CopyUseBundle(saved);
            var state = JsonUtility.FromJson<FacilityRuntimeState>(tampered.state);
            state.pendingUses[0].publicationKey += "-wrong";
            tampered.state = JsonUtility.ToJson(state);
            ValidateUseBundle(tampered, false);
        }
        using var restored = new FacilityObservationScenario(saved, day: 99);
        Require(restored.Publisher.ReconcilePendingVisit(restored.Facility).DurablyCommitted, "Fresh observer replay failed.");
        Require(restored.Facility.FacilityState.completedUses == 1 && Mathf.Approximately(restored.Facility.FacilityState.cleanliness, 98.5f)
            && restored.Facility.FacilityState.pendingUses.Count == 0 && restored.NativeCount == 1 && restored.Notifications == 1,
            "Replay repeated gameplay effects or failed to retire pending publication.");
        var row = restored.Outcomes.Ledger.CaptureGameplayOutcomes().exactOutcomes
            .Concat(restored.Outcomes.Ledger.CaptureGameplayOutcomes().outbox).Single();
        Require(row.absoluteDay == 7, "Replay rebound the original visit to the current day.");
        string final = JsonUtility.ToJson(restored.Capture());
        restored.Publisher.ReconcilePendingVisit(restored.Facility);
        Require(JsonUtility.ToJson(restored.Capture()) == final && restored.Notifications == 1, "Repeated recovery changed state.");
        ValidateUseBundle(restored.Capture(), true);
    }

    [Serializable]
    private sealed class FacilityUseBundle
    {
        public string facilityId, state;
        public GameplayOutcomeLedgerSaveData ledger;
        public DungeonMigratedProducerOutcomeSaveData counters;
    }
    private static FacilityUseBundle CopyUseBundle(FacilityUseBundle value) =>
        JsonUtility.FromJson<FacilityUseBundle>(JsonUtility.ToJson(value));

    private static void ValidateUseBundle(FacilityUseBundle saved, bool expected)
    {
        var report = new DungeonGameRestoreReport();
        FacilityUseFactPreflight.Validate(new ModularFacilityWorldSaveData
        {
            buildings = new List<ModularFacilityBuildingSaveData> { new()
            {
                persistentInstanceId = saved.facilityId,
                stateModules = new List<BuildingStateModuleSaveData> { new()
                { moduleId = BuildingStateModuleIds.FacilityOperation, version = FacilityRuntimeStateModule.Version, payload = saved.state } }
            } }
        }, saved.ledger, saved.counters, report);
        Require(report.Success == expected, "Facility save join mismatch: " + string.Join(";", report.Errors));
    }

    private static void RejectUse(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Expected facility operation rejection.");
    }

    private sealed class FacilityObservationScenario : IDisposable
    {
        internal readonly BuildableObject Facility;
        internal readonly MigratedProducerOutcomeEditorFixture Outcomes;
        internal readonly BuildingVisitEventPublisher Publisher;
        internal readonly FacilityObservationTransport Transport;
        internal readonly FacilityRuntimeStateModule Module;
        internal readonly CharacterActor visitor;
        private readonly EditorFacilityUseFactFixture observation;
        private readonly IDisposable notification;
        internal int Notifications;
        internal int NativeCount => Outcomes.Ledger.CaptureGameplayOutcomes().exactOutcomes.Count
            + Outcomes.Ledger.CaptureGameplayOutcomes().outbox.Count + Outcomes.Ledger.CaptureGameplayOutcomes().tombstones.Count;
        internal FacilityObservationScenario(FacilityUseBundle saved = null, int day = 7)
        {
            Outcomes = new MigratedProducerOutcomeEditorFixture(saved?.ledger.runId ?? "run:b118:" + Guid.NewGuid().ToString("N"));
            if (saved != null)
            {
                var candidate = Outcomes.Ledger.PrepareGameplayOutcomeRestore(saved.ledger);
                Outcomes.Ledger.BeginRestoreCandidate(); Outcomes.Ledger.PublishGameplayOutcomeRestore(candidate);
                Outcomes.Ledger.PublishRestoreCandidate(); Outcomes.Ledger.CompleteRestoreCandidate();
                Outcomes.Transaction.Restore(Outcomes.Transaction.PrepareRestore(saved.counters));
            }
            observation = new EditorFacilityUseFactFixture(Outcomes);
            Transport = new FacilityObservationTransport(observation.Facts);
            var events = new GameEventBus();
            notification = events.Subscribe<FacilityVisitEvent>(_ => Notifications++);
            Publisher = new BuildingVisitEventPublisher(events, new FixedGameSessionStateProvider(day), Transport, observation.Facts);
            visitor = RegularCustomerScenario.CreateCustomerForEntryFixture();
            Facility = RegularCustomerScenario.CreateFacilityForEntryFixture();
            Module = new FacilityRuntimeStateModule(Facility);
            if (saved != null)
            {
                Facility.RestorePersistentIdentity(new BuildingInstanceId(saved.facilityId));
                Require(Module.TryRestoreState(Module.CurrentVersion, saved.state, out string error), "Facility restore failed:" + error);
                Facility.BuildingData.objectName = "Changed after restoration";
            }
        }
        internal CharacterFacilityUseOutcomeReceipt Receipt()
        {
            long sequence = Facility.AllocateFacilityUseOperationSequence();
            return new CharacterFacilityUseOutcomeReceipt
            {
                OperationSequence = sequence,
                OperationId = FacilityUseCompletedFact.OperationIdentity(Facility.RequirePersistentInstanceId().Value, sequence),
                ActorId = visitor.Identity.PersistentId, ActorDisplayName = visitor.BuildingDisplayName,
                FacilityRole = FacilityRole.None.ToString(), Status = CharacterFacilityUseOutcomeStatus.Completed,
                EffectsCommitted = true
            };
        }
        internal FacilityVisitCommitResult Commit(CharacterFacilityUseOutcomeReceipt receipt) => Publisher.CommitVisit(CharacterActor.From(visitor), Facility, receipt);
        internal FacilityUseBundle Capture() => new()
        {
            facilityId = Facility.RequirePersistentInstanceId().Value, state = Module.CaptureState(),
            ledger = Outcomes.Ledger.CaptureGameplayOutcomes(), counters = Outcomes.Transaction.Capture()
        };
        public void Dispose()
        {
            notification.Dispose(); observation.Dispose();
            if (Facility?.BuildingData != null) UnityEngine.Object.DestroyImmediate(Facility.BuildingData);
            if (Facility != null) UnityEngine.Object.DestroyImmediate(Facility.gameObject);
            if (visitor?.data != null) UnityEngine.Object.DestroyImmediate(visitor.data);
            if (visitor != null) UnityEngine.Object.DestroyImmediate(visitor.gameObject);
        }
    }

    private sealed class FacilityObservationTransport : IDomainFactPublisher
    {
        private readonly DomainFactDispatcher inner;
        internal bool UnknownBefore, UnknownAfter;
        internal Action DuringPublish;
        internal FacilityObservationTransport(DomainFactDispatcher inner) => this.inner = inner;
        public bool TryReserve<T>(in T fact, out DomainFactLease lease, out string failure) => inner.TryReserve(fact, out lease, out failure);
        public DomainFactDelivery Publish<T>(in DomainFactLease lease, in T fact)
        {
            DuringPublish?.Invoke();
            if (UnknownBefore) return DomainFactDelivery.Uncertain("b118-before-commit");
            var delivered = inner.Publish(lease, fact);
            return UnknownAfter ? DomainFactDelivery.Uncertain("b118-after-commit") : delivered;
        }
        public bool PublishBatch(IReadOnlyList<DomainFactEmission> facts, DomainFactDelivery[] results, out string failure) =>
            inner.PublishBatch(facts, results, out failure);
        public DomainFactDelivery Replay<T>(in T fact) => inner.Replay(fact);
        public void Cancel(in DomainFactLease lease) => inner.Cancel(lease);
    }
}
#endif
