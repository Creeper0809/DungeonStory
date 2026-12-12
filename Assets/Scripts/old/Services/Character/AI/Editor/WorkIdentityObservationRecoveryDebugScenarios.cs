#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DungeonStory.Foundation.Facts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class WorkCompletionIdentityCausalProductionEntryDebugScenarios
{
    internal const string IdentityBeforeName = "Audit.IdentityCheckpoint.FullDto";
    internal const string IdentityAfterName = "Audit.IdentityCheckpoint.EntryRefs";
    internal const string IdentityWriteBeforeName = "Audit.IdentityCheckpoint.FullDtoWrite";
    internal const string IdentityWriteAfterName = "Audit.IdentityCheckpoint.EntryRefsWrite";

    internal static string VerifyIdentityStoreCheckpoint()
    {
        var store = new CharacterIdentityStateStore();
        const string a = "character:checkpoint:a", b = "character:checkpoint:b";
        store.Set(a, "trait:qa+escape", "rule:qa%one", 1, "original-a");
        store.Set(b, "trait:qa", "rule:qa", 1, "original-b");
        string View() => JsonConvert.SerializeObject(store.Capture());
        string original = View(); long revision = store.Revision;
        var snapshot = store.CaptureTransactionSnapshot();
        store.Set(a, "trait:qa+escape", "rule:qa%one", 1, "changed-a");
        store.Set(b, "trait:qa", "rule:qa", 1, "cross-actor-change");
        store.Set(a, "trait:new", "rule:new", 1, "new-key");
        store.RemoveCharacter(b);
        snapshot.Restore();
        Require(View() == original && store.Revision > revision, "Global identity preimage did not restore all writes/removal.");
        var exported = store.Capture(); exported[0].rules[0].statePayload = "export-mutation";
        Require(store.TryGet(a, "trait:qa+escape", "rule:qa%one", out var rule), "Identity state missing.");
        rule.statePayload = "try-get-mutation"; snapshot.Restore();
        Require(View() == original, "Identity checkpoint shared an external mutable DTO.");
        var outer = store.CaptureTransactionSnapshot();
        store.Set(a, "trait:qa+escape", "rule:qa%one", 1, "outer"); string middle = View();
        var inner = store.CaptureTransactionSnapshot(); store.RemoveRule(a, "trait:qa+escape", "rule:qa%one");
        inner.Restore(); Require(View() == middle, "Nested identity restore lost the parent preimage.");
        outer.Restore(); Require(View() == original, "Outer identity restore lost its preimage.");
        var acrossRestore = store.CaptureTransactionSnapshot();
        store.RestoreTrustedTransactionSnapshot(Array.Empty<CharacterIdentityRuntimeStateSaveData>());
        acrossRestore.Restore(); Require(View() == original, "Identity checkpoint did not survive trusted root restore.");
        return "PASS_IDENTITY_ENTRY_CHECKPOINT; global/cross-actor/add/remove; external DTO isolation; nested/trusted restore; canonical capture and revision invalidation";
    }

    internal static Action CreateIdentityCheckpointProbe(ICharacterWorldQuery world,
        CharacterIdentityStateStore actual, out string report)
    {
        var ids = world.Characters.Where(a => a != null && a.Identity != null).Take(300)
            .Select(a => a.Identity.PersistentId).ToArray();
        Require(ids.Length == 300, "Identity checkpoint probe needs actual300actor IDs.");
        CharacterIdentityStateStore Seed()
        {
            var store = new CharacterIdentityStateStore();
            foreach (string id in ids)
            for (int rule = 0; rule < 3; rule++) store.Set(id, "trait:qa-checkpoint", "rule:qa-" + rule, 1, "{}");
            return store;
        }
        var large = Seed(); var writeOld = Seed(); var writeNew = Seed();
        var stores = new[] { actual, large };
        var oldBuffers = new IReadOnlyList<CharacterIdentityRuntimeStateSaveData>[stores.Length];
        var newBuffers = new CharacterIdentityStateStore.TransactionSnapshot[stores.Length];
        IReadOnlyList<CharacterIdentityRuntimeStateSaveData> oldWrite = null;
        CharacterIdentityStateStore.TransactionSnapshot newWrite = default;
        foreach (var store in stores) { store.Capture(); store.CaptureTransactionSnapshot(); }
        int actualRules = actual.Capture().Sum(c => c.rules.Count);
        report = "PASS_IDENTITY_CHECKPOINT; actualRules=" + actualRules
            + "; controlledRules=900; global preimage retained; no-write and one-key-write; shallow refs versus full DTO, not natural command frequency";
        var before = new Unity.Profiling.ProfilerMarker(IdentityBeforeName); var after = new Unity.Profiling.ProfilerMarker(IdentityAfterName);
        var writeBefore = new Unity.Profiling.ProfilerMarker(IdentityWriteBeforeName); var writeAfter = new Unity.Profiling.ProfilerMarker(IdentityWriteAfterName);
        int remaining = 6, order = 0;
        void Old() { for (int i = 0; i < stores.Length; i++) oldBuffers[i] = stores[i].Capture(); }
        void New() { for (int i = 0; i < stores.Length; i++) newBuffers[i] = stores[i].CaptureTransactionSnapshot(); }
        return () =>
        {
            if (remaining-- <= 0) return;
            if ((order++ & 1) == 0)
            { using (before.Auto()) Old(); using (after.Auto()) New(); }
            else { using (after.Auto()) New(); using (before.Auto()) Old(); }
            using (writeBefore.Auto()) { oldWrite = writeOld.Capture(); writeOld.Set(ids[0], "trait:qa-checkpoint", "rule:qa-0", 1, "changed"); }
            using (writeAfter.Auto()) { newWrite = writeNew.CaptureTransactionSnapshot(); writeNew.Set(ids[0], "trait:qa-checkpoint", "rule:qa-0", 1, "changed"); }
            Require(oldBuffers[1].Count == 300 && oldWrite.Count == 300, "Identity baseline changed size.");
        };
    }

    internal static void VerifyDetachedObservationPreflight()
    {
        Require(typeof(IDungeonDetachedCapturedSavePreflightValidator)
            .IsAssignableFrom(typeof(WorkIdentityObservationPreflight)),
            "Work identity preflight must use captured worker validation.");
        Context.VerifyObservationRecovery(commitBeforeLoss: false);
        Context.VerifyObservationRecovery(commitBeforeLoss: true);
        Debug.Log("WORK_IDENTITY_DETACHED_PREFLIGHT=PASS; real crop child; pending/completed; tamper rejection; no duplicate effects");
    }

    public static void RunWorkIdentityObservationBatch()
    {
        var failures = new List<Exception>();
        void Run(string name, Action check)
        {
            try { check(); }
            catch (Exception error) { Debug.LogException(error); failures.Add(new InvalidOperationException(name, error)); }
        }
        Run("cursor", () => Require(WorkCompletionIdentityOutcomeDebugScenarios.RunAll(true), "Work identity cursor tests failed."));
        Run("causal owner", () => Require(RunCausalOwnerFamily(true), "Work identity production family failed."));
        Run("surgery completion", () =>
        {
            WorkTerminalIdentityOwnershipDebugScenarios.RunCompletionObserverFocused();
            Debug.Log("B121 surgery completion observer boundaries PASS");
        });
        Run("husbandry completion", () => Debug.Log(VerifyHusbandryCompletionFactFocused()));
        Run("lost ACK before commit", () => Context.VerifyObservationRecovery(commitBeforeLoss: false));
        Run("lost ACK after commit", () => Context.VerifyObservationRecovery(commitBeforeLoss: true));
        if (failures.Count != 0) throw new AggregateException("B121 work identity observer checks failed", failures);
        Debug.Log("B121 work identity observer batch PASS");
    }

    private sealed partial class Context
    {
        private void ValidateObservationSave(CharacterNarrativeWorldSaveData narrative, GameplayOutcomeLedgerSaveData incoming)
        {
            var report = ValidateObservationSaveOnWorker(narrative, incoming);
            Require(report.Success, string.Join(";", report.Errors));
        }

        private DungeonGameRestoreReport ValidateObservationSaveOnWorker(
            CharacterNarrativeWorldSaveData narrative, GameplayOutcomeLedgerSaveData incoming) =>
            Task.Run(() =>
            {
                var report = new DungeonGameRestoreReport();
                WorkIdentityObservationPreflight.Validate(narrative, incoming, registry, report);
                return report;
            }).GetAwaiter().GetResult();

        internal static void VerifyObservationRecovery(bool commitBeforeLoss)
        {
            string owner = "owner:work-observation-recovery:" + (commitBeforeLoss ? "after" : "before");
            JObject saved;
            using (var source = new Context("work-observation-recovery", owner, null,
                inner => new LostObservationAck(inner, commitBeforeLoss)))
            {
                EnvironmentCropProductionEntryDebugScenarios.RunHarvestForWorkIdentity(source.registry, source.ledger,
                    source.ChildKey(0).OperationId.Value, source.PlotId(0), source.actorFixture.Actor, FirstDay);
                var request = source.CreateRequest(0);
                var before = JToken.FromObject(source.identityStates.Capture());
                var result = source.adapter.EnsureApplied(request);
                Require(result.Status == WorkCompletionIdentityDeliveryStatus.Deferred,
                    "Unknown observation ACK must retain effects and defer: " + result.FailureReason);
                var narrative = new CharacterNarrativeWorldSaveData
                {
                    identityStates = source.identityStates.Capture().ToList(),
                    workCompletionDeliveries = source.deliveries.Capture().ToList()
                };
                Require(narrative.workCompletionDeliveries.Single().disposition ==
                    WorkCompletionIdentityDeliveryDisposition.EffectsAppliedPendingObservation,
                    "Unknown ACK lost its pending observation.");
                Require(!JToken.DeepEquals(before, JToken.FromObject(narrative.identityStates)),
                    "Real identity effects were not applied before lost ACK.");
                var outcomes = source.ledger.CaptureGameplayOutcomes();
                source.ValidateObservationSave(narrative, outcomes);
                saved = JObject.Parse(new JObject
                {
                    ["narrative"] = JToken.FromObject(narrative),
                    ["outcomes"] = JToken.FromObject(outcomes),
                    ["stats"] = CaptureStats(source.actorFixture.Actor)
                }.ToString(Formatting.None));
            }
            using (var restored = new Context("work-observation-recovery", owner, null))
            {
                var narrative = saved["narrative"].ToObject<CharacterNarrativeWorldSaveData>();
                var outcomes = saved["outcomes"].ToObject<GameplayOutcomeLedgerSaveData>();
                restored.ValidateObservationSave(narrative, outcomes);
                var candidate = restored.ledger.PrepareGameplayOutcomeRestore(outcomes);
                restored.ledger.BeginRestoreCandidate();
                restored.ledger.PublishGameplayOutcomeRestore(candidate);
                restored.ledger.PublishRestoreCandidate();
                restored.ledger.CompleteRestoreCandidate();
                restored.identityStates.RestoreTrustedTransactionSnapshot(narrative.identityStates);
                restored.deliveries.Restore(narrative.workCompletionDeliveries);
                RestoreStats(restored.actorFixture.Actor, saved["stats"]);
                var identityBefore = JToken.FromObject(restored.identityStates.Capture());
                var statsBefore = CaptureStats(restored.actorFixture.Actor);
                restored.adapter.Tick();
                var cursor = restored.deliveries.Capture().Single();
                Require(cursor.disposition == WorkCompletionIdentityDeliveryDisposition.EffectsAppliedWithOutcome,
                    "Restored pending observation did not converge.");
                Require(JToken.DeepEquals(identityBefore, JToken.FromObject(restored.identityStates.Capture()))
                    && JToken.DeepEquals(statsBefore, CaptureStats(restored.actorFixture.Actor)),
                    "Observation recovery reapplied gameplay effects.");
                restored.RequireOutcome(restored.CreateRequest(0), 1, true);
                Require(restored.adapter.EnsureApplied(restored.CreateRequest(0)).Status ==
                    WorkCompletionIdentityDeliveryStatus.AlreadyApplied, "Completed retry was not deduplicated.");
                restored.adapter.Tick();
                narrative.workCompletionDeliveries = restored.deliveries.Capture().ToList();
                outcomes = restored.ledger.CaptureGameplayOutcomes();
                restored.ValidateObservationSave(narrative, outcomes);
                foreach (string field in new[] { "characterDisplayName", "publicationKey", "publicationFingerprint" })
                {
                    var tampered = JToken.FromObject(narrative).ToObject<CharacterNarrativeWorldSaveData>();
                    var row = tampered.workCompletionDeliveries.Single();
                    if (field == "characterDisplayName") row.observation.characterDisplayName += " changed";
                    else if (field == "publicationKey") row.publicationKey += "changed";
                    else row.publicationFingerprint = new string('0', 64);
                    var report = restored.ValidateObservationSaveOnWorker(tampered, outcomes);
                    Require(!report.Success, "Changed observation save was accepted: " + field);
                }
                Require(restored.Apply(1, 1), "Recovered stream could not apply its next real harvest.");
            }
            Debug.Log("B121 work identity lost ACK " + (commitBeforeLoss ? "after" : "before")
                + " commit -> JSON fresh-owner recovery -> no duplicate effects PASS");
        }
    }

    private sealed class LostObservationAck : IDomainFactStagingPublisher
    {
        private readonly IDomainFactStagingPublisher inner;
        private readonly bool commitBeforeLoss;
        internal LostObservationAck(IDomainFactStagingPublisher inner, bool commitBeforeLoss)
        { this.inner = inner; this.commitBeforeLoss = commitBeforeLoss; }
        public bool TryStage<T>(in T fact, out IDomainFactStage stage, out string failure)
        {
            if (!inner.TryStage(fact, out var original, out failure)) { stage = null; return false; }
            stage = new Stage(original, commitBeforeLoss);
            return true;
        }
        private sealed class Stage : IDomainFactStage
        {
            private readonly IDomainFactStage inner;
            private readonly bool commitBeforeLoss;
            internal Stage(IDomainFactStage inner, bool commitBeforeLoss)
            { this.inner = inner; this.commitBeforeLoss = commitBeforeLoss; }
            public string OperationKey => inner.OperationKey;
            public long OwnerRevision => inner.OwnerRevision;
            public bool IsReplay => inner.IsReplay;
            public bool IsActive => inner.IsActive;
            public DomainFactDelivery Commit()
            {
                if (commitBeforeLoss) inner.Commit();
                return DomainFactDelivery.Uncertain("fixture:lost-observation-ack");
            }
            public void Cancel() => inner.Cancel();
        }
    }
}
#endif
