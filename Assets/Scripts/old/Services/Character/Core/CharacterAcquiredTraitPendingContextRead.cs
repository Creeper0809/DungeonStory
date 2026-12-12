using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Unity.Profiling;

// Each synchronous validation owns its request bindings. Weak lineage entries
// retain only detached raw context proofs and hashes, never requests/materials.
internal sealed class CharacterAcquiredTraitPendingContextRead
{
    private static readonly ProfilerMarker CaptureMarker = new("AcquiredTrait.Pending.PublicContext.Capture");
    private static readonly ProfilerMarker ReuseMarker = new("AcquiredTrait.Pending.PublicContext.Reused");
    private static readonly ProfilerMarker CacheCheckMarker = new("AcquiredTrait.Pending.PublicContext.CacheCheck");
    private static readonly ProfilerMarker CacheHitMarker = new("AcquiredTrait.Pending.PublicContext.CacheHit");
    private static readonly ProfilerMarker CacheStoreMarker = new("AcquiredTrait.Pending.PublicContext.CacheStore");
    private static readonly ProfilerMarker PreparedMarker = new("AcquiredTrait.Pending.PublicContext.Prepared");
    private static readonly ProfilerMarker PreparedCaptureMarker = new("AcquiredTrait.Pending.PublicContext.PreparedCapture");
    private static readonly ConditionalWeakTable<object, CacheSlot> ContextProofs = new();
    private static readonly ConditionalWeakTable<object, CacheSlot>.CreateValueCallback CreateSlot = _ => new CacheSlot();
    private static readonly Func<string, string, bool> StringEqual = (a, b) => a == b;
    private static readonly Func<NarrativePublicEntitySnapshot, NarrativePublicEntitySnapshot, bool> EntityEqual = SameEntity;
    private static readonly Func<NarrativePublicFactSnapshot, NarrativePublicFactSnapshot, bool> FactEqual = SameFact;
    private static readonly Func<NarrativePublicEventSnapshot, NarrativePublicEventSnapshot, bool> EventEqual = SameEvent;
    private static readonly Func<NarrativePublicMotifSnapshot, NarrativePublicMotifSnapshot, bool> MotifEqual = SameMotif;
    private CharacterAcquiredTraitPendingRequestState request;
    private NarrativePublicContextMaterialSnapshot originalContext;
    private NarrativePublicContextMaterialSnapshot context;
    private string target;
    private string[] evidence;
    private string semanticHash;

    internal static CharacterAcquiredTraitPendingContextRead Create(CharacterAcquiredTraitAggregateState state) =>
        state?.pendingRequests?.Count == 1 && state.pendingRequests[0]?.publicContextVersion == 1 ? new() : null;

    // Capture owns the new DTO, so its source is the already validated immutable
    // material. This local read never publishes a cross-call proof.
    internal static CharacterAcquiredTraitPendingContextRead CapturePrepared(
        CharacterAcquiredTraitPendingRequestState candidate, NarrativePublicContextMaterial material)
    {
        using var capture = PreparedCaptureMarker.Auto();
        candidate.publicContextVersion = material == null ? 0 : 1;
        candidate.publicContext = material?.CaptureSnapshot();
        if (!candidate.OwnsPublicContext(material)) return null;
        var read = new CharacterAcquiredTraitPendingContextRead();
        read.Remember(candidate, material);
        return read;
    }

    internal bool TryRestoreValidatedContext(CharacterAcquiredTraitPendingRequestState candidate)
    {
        Clear();
        using var check = CacheCheckMarker.Auto();
        if (!CanCapture(candidate)
            || !ContextProofs.TryGetValue(candidate.EffectContextReadIdentity, out CacheSlot slot))
            return false;
        ContextProof proof = slot.Read();
        if (proof == null || !proof.Matches(candidate)) return false;
        using var hit = CacheHitMarker.Auto();
        request = candidate;
        originalContext = candidate.publicContext;
        context = proof.Context;
        target = proof.Target;
        evidence = proof.Evidence;
        semanticHash = proof.SemanticHash;
        return true;
    }

    internal void RestoreContext(CharacterAcquiredTraitPendingRequestState candidate)
    {
        if (semanticHash != null && Matches(candidate))
        {
            using var prepared = PreparedMarker.Auto();
            return;
        }
        if (TryRestoreValidatedContext(candidate)) return;
        // Only this exact successful restore may publish a cross-call proof.
        // Remember remains a local-read operation and cannot prime that cache.
        var material = candidate.RestorePublicContext();
        Remember(candidate, material);
        if (semanticHash == null) return;
        using var store = CacheStoreMarker.Auto();
        ContextProofs.GetValue(candidate.EffectContextReadIdentity, CreateSlot).Write(
            new ContextProof(context, target, evidence, semanticHash));
    }

    internal void Remember(CharacterAcquiredTraitPendingRequestState candidate, NarrativePublicContextMaterial value)
    {
        Clear();
        if (value == null || !CanCapture(candidate)) return;
        using var capture = CaptureMarker.Auto();
        request = candidate;
        originalContext = candidate.publicContext;
        context = originalContext.Clone();
        target = candidate.targetPersistentId;
        evidence = candidate.evidenceFactIds?.ToArray();
        semanticHash = value.SemanticHash;
        // Clone normalizes null strings and omits null rows. Such an input is
        // deliberately not reusable unless the clone is also an exact raw copy.
        if (!Matches(candidate)) Clear();
    }

    internal bool TryGetSemanticHash(CharacterAcquiredTraitPendingRequestState candidate, out string value)
    {
        value = null;
        if (semanticHash == null || !Matches(candidate)) { Clear(); return false; }
        using var reuse = ReuseMarker.Auto();
        value = semanticHash;
        return true;
    }

    private bool Matches(CharacterAcquiredTraitPendingRequestState candidate) =>
        ReferenceEquals(request, candidate) && CanCapture(candidate)
        && ReferenceEquals(originalContext, candidate.publicContext) && target == candidate.targetPersistentId
        && SameRows(evidence, candidate.evidenceFactIds, StringEqual) && SameContext(context, candidate.publicContext);

    private sealed class CacheSlot
    {
        private ContextProof proof;
        internal ContextProof Read() => Volatile.Read(ref proof);
        internal void Write(ContextProof value) => Volatile.Write(ref proof, value);
    }

    private sealed class ContextProof
    {
        internal readonly NarrativePublicContextMaterialSnapshot Context;
        internal readonly string Target;
        internal readonly string[] Evidence;
        internal readonly string SemanticHash;

        internal ContextProof(NarrativePublicContextMaterialSnapshot context, string target,
            string[] evidence, string semanticHash)
        { Context = context; Target = target; Evidence = evidence; SemanticHash = semanticHash; }

        // The caller has admitted only exact List types. Every raw value is
        // compared; claimed hashes and revision/identity alone grant no reuse.
        internal bool Matches(CharacterAcquiredTraitPendingRequestState candidate) =>
            Target == candidate.targetPersistentId
            && SameRows(Evidence, candidate.evidenceFactIds, StringEqual)
            && SameContext(Context, candidate.publicContext);
    }

    private static bool CanCapture(CharacterAcquiredTraitPendingRequestState candidate)
    {
        var snapshot = candidate?.publicContext;
        // A List subclass can implement its own enumerable/indexer callbacks.
        // Proof creation/comparison must never add calls to user collection code.
        return candidate?.publicContextVersion == 1 && snapshot != null && Concrete(candidate.evidenceFactIds)
            && Concrete(snapshot.entities) && Concrete(snapshot.publicFacts) && Concrete(snapshot.events)
            && Concrete(snapshot.motifs) && Concrete(snapshot.backgroundFactIds) && Concrete(snapshot.relationshipFactIds)
            && Concrete(snapshot.memoryFactIds) && Concrete(snapshot.priorHistoryFactIds);
    }

    private static bool Concrete<T>(List<T> values) => values != null && values.GetType() == typeof(List<T>);

    private void Clear()
    {
        request = null; originalContext = null; context = null; target = null; evidence = null; semanticHash = null;
    }

    private static bool SameContext(NarrativePublicContextMaterialSnapshot a, NarrativePublicContextMaterialSnapshot b) =>
        a != null && b != null && a.schemaVersion == b.schemaVersion && a.profileId == b.profileId
        && a.subjectId == b.subjectId && a.subjectKind == b.subjectKind && a.cultureStyleId == b.cultureStyleId
        && a.requireCharacterFact == b.requireCharacterFact && a.requireMotif == b.requireMotif
        && a.selectionPolicyId == b.selectionPolicyId && a.availableFactCount == b.availableFactCount
        && a.omittedFactCount == b.omittedFactCount && a.semanticHash == b.semanticHash
        && SameRows(a.entities, b.entities, EntityEqual) && SameRows(a.publicFacts, b.publicFacts, FactEqual)
        && SameRows(a.events, b.events, EventEqual) && SameRows(a.motifs, b.motifs, MotifEqual)
        && SameRows(a.backgroundFactIds, b.backgroundFactIds, StringEqual)
        && SameRows(a.relationshipFactIds, b.relationshipFactIds, StringEqual)
        && SameRows(a.memoryFactIds, b.memoryFactIds, StringEqual)
        && SameRows(a.priorHistoryFactIds, b.priorHistoryFactIds, StringEqual);

    private static bool SameRows<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (!same(a[i], b[i])) return false;
        return true;
    }

    private static bool SameEntity(NarrativePublicEntitySnapshot a, NarrativePublicEntitySnapshot b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.entityId == b.entityId && a.kind == b.kind && a.displayName == b.displayName;

    private static bool SameFact(NarrativePublicFactSnapshot a, NarrativePublicFactSnapshot b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.factId == b.factId && a.domain == b.domain
        && a.originalFactId == b.originalFactId && a.sourceSubjectId == b.sourceSubjectId && a.subjectId == b.subjectId
        && a.text == b.text && a.priority == b.priority && a.category == b.category && a.outcome == b.outcome
        && a.hasLastDay == b.hasLastDay && a.lastDay == b.lastDay && a.hasCount == b.hasCount && a.count == b.count
        && a.hasMilestoneCount == b.hasMilestoneCount && a.milestoneCount == b.milestoneCount && a.totalValueDecimal == b.totalValueDecimal;

    private static bool SameEvent(NarrativePublicEventSnapshot a, NarrativePublicEventSnapshot b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.factId == b.factId && a.evidenceId == b.evidenceId
        && a.actorId == b.actorId && a.targetId == b.targetId && a.eventType == b.eventType && a.outcome == b.outcome
        && a.hasDay == b.hasDay && a.day == b.day && a.count == b.count && a.hasGeneration == b.hasGeneration && a.generation == b.generation;

    private static bool SameMotif(NarrativePublicMotifSnapshot a, NarrativePublicMotifSnapshot b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.stableId == b.stableId && a.label == b.label && a.priority == b.priority;
}
