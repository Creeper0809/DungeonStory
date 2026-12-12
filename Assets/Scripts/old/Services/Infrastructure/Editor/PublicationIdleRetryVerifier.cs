#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DungeonStory.Characters;
using DungeonStory.Foundation.Facts;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class PublicationIdleRetryVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_PUBLICATION_IDLE_QA") == "1";
    internal static readonly string[] MarkerNames = { "Audit.PublicationIdle.0.Before", "Audit.PublicationIdle.0.After",
        "Audit.PublicationIdle.1000.Before", "Audit.PublicationIdle.1000.After", "Audit.PublicationIdle.10000.Before", "Audit.PublicationIdle.10000.After" };
    private static readonly int[] Sizes = { 0, 1000, 10000 };
    private static readonly Type[] Types = { typeof(CharacterSkillAcquisitionPublicationRuntime), typeof(CharacterTraitInferencePublicationRuntime),
        typeof(CharacterTraitReactionPublicationRuntime), typeof(VisitorExitPublicationRuntime), typeof(SocialInteractionPublicationRuntime), typeof(MemoryErasurePublicationRuntime) };
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    internal static JObject Controlled()
    {
        checks = 0;
        var cases = Enumerable.Range(0, 6).Select(Create).ToArray();
        try
        {
            WaitUntilDue(cases);
            foreach (var c in cases)
            {
                c.Publish(Mode.Delivered); CheckCount(c.Owner, 0);
                c.Tick(); // Empty idle ticks must not postpone newly pending work.
                c.Publish(Mode.Uncertain); CheckCount(c.Owner, 1);
                c.Spy.Behavior = Mode.Delivered; int replay = c.Spy.ReplayCalls; c.Tick();
                Check(c.Spy.ReplayCalls == replay + 1, c.Name + ": new pending work was postponed after an idle tick"); CheckCount(c.Owner, 0);
                c.Publish(Mode.Rejected); CheckCount(c.Owner, c.Kind == 5 ? 1 : 0);
                c.Spy.Behavior = Mode.Delivered; c.Recover(); CheckCount(c.Owner, 0);
                bool threw = false;
                try { c.Publish(Mode.Throw); }
                catch (InvalidOperationException error) when (error.Message == "qa:publication-precommit") { threw = true; }
                Check(threw == (c.Kind < 3), c.Name + ": escaped-publication failure contract changed");
                CheckCount(c.Owner, c.Kind < 3 ? 0 : 1);
                c.Spy.Behavior = Mode.Delivered; c.Recover(); CheckCount(c.Owner, 0);
                c.AllowRollback = false; c.RetainRollback();
                Check(!c.Recover(), c.Name + ": failed rollback was dropped"); CheckCount(c.Owner, 0);
                c.AllowRollback = true; Check(c.Recover(), c.Name + ": rollback retry failed");
                object completed = c.Capture();
                c.Publish(Mode.Uncertain); object pending = c.Capture(); CheckCount(c.Owner, 1);
                var participant = (IDungeonRestoreTransactionParticipant)c.Owner;
                participant.BeginRestoreCandidate(); c.Restore(completed); CheckCount(c.Owner, 1);
                participant.PublishRestoreCandidate(); CheckCount(c.Owner, 0);
                participant.RollbackPublishedRestoreCandidate(); CheckCount(c.Owner, 1);
                c.Restore(completed); CheckCount(c.Owner, 0);
                participant.BeginRestoreCandidate(); c.Restore(pending); participant.PublishRestoreCandidate();
                participant.CompleteRestoreCandidate(); CheckCount(c.Owner, 1);
                c.Spy.Behavior = Mode.Uncertain; Check(!c.Recover(), c.Name + ": unresolved replay was hidden"); CheckCount(c.Owner, 1);
                c.Spy.Behavior = Mode.Delivered; Check(c.Recover(), c.Name + ": replay did not recover"); CheckCount(c.Owner, 0);
                if (c.Kind == 5) { c.Publish(Mode.Discard); CheckCount(c.Owner, 0); }
            }
            return new JObject { ["status"] = "PASS_PUBLICATION_IDLE_TRANSITIONS", ["runtimes"] = cases.Length, ["checks"] = checks,
                ["scope"] = "complete/pending, unchanged idle-to-new-work retry timing, rejection/escaped failure, rollback retry, staged restore publish/rollback/complete, replay and prepared erasure discard" };
        }
        finally { foreach (var c in cases) c.Dispose(); }
    }

    internal static JObject Actual(IObjectResolver container)
    {
        var rows = new JArray();
        foreach (Type type in Types)
        {
            object owner = container.Resolve(type);
            int pending = Pending(owner); CheckCount(owner, pending);
            rows.Add(new JObject { ["runtime"] = type.Name, ["pending"] = pending, ["history"] = Rows(owner).Cast<object>().Count() });
        }
        return new JObject { ["status"] = "PASS_ACTUAL_PUBLICATION_PENDING_COUNTS", ["owners"] = rows };
    }

    internal static Action CreateRawProbe()
    {
        var groups = Sizes.Select(size => Enumerable.Range(0, 6).Select(kind => Benchmark(kind, size)).ToArray()).ToArray();
        WaitUntilDue(groups.SelectMany(group => group));
        var before = groups.Select(group => group.Select(OldPredicate).ToArray()).ToArray();
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        return () =>
        {
            for (int group = 0; group < groups.Length; group++)
            {
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            }
            reverse = !reverse;
        };
        void Run(int group, bool old)
        {
            using (markers[group * 2 + (old ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
                for (int kind = 0; kind < 6; kind++)
                    if (old) { if (before[group][kind]()) throw new InvalidOperationException("Completed-history benchmark contains pending work."); }
                    else groups[group][kind].Tick();
        }
    }

    private static Func<bool> OldPredicate(Case c)
    {
        // Same typed predicate as the original idle branch; no per-row reflection.
        object owner = c.Owner;
        if (owner is CharacterSkillAcquisitionPublicationRuntime) { var rows = (Dictionary<(string, long), CharacterSkillAcquisitionPublicationData>)Field(owner, "rows"); return () => rows.Values.Any(row => row.pending); }
        if (owner is CharacterTraitInferencePublicationRuntime) { var rows = (Dictionary<(string, long), CharacterTraitInferencePublicationData>)Field(owner, "rows"); return () => rows.Values.Any(row => row.pending); }
        if (owner is CharacterTraitReactionPublicationRuntime) { var rows = (Dictionary<(string, long), CharacterTraitReactionPublicationData>)Field(owner, "rows"); return () => rows.Values.Any(row => row.pending); }
        if (owner is MemoryErasurePublicationRuntime) { var rows = (Dictionary<long, MemoryErasurePublicationData>)Field(owner, "rows"); return () => rows.Values.Any(row => row.pending); }
        if (owner is VisitorExitPublicationRuntime) { var state = (VisitorExitPublicationSaveData)Field(owner, "state"); return () => state.observations.Any(row => row.pending); }
        var social = (SocialInteractionPublicationSaveData)Field(owner, "state"); return () => social.observations.Any(row => row.pending);
    }

    private static Case Benchmark(int kind, int count)
    {
        var c = Create(kind); c.Publish(Mode.Delivered);
        object saved = c.Capture(); IList list = (IList)saved.GetType().GetField("observations").GetValue(saved);
        object template = list[0]; list.Clear();
        for (int i = 0; i < count; i++)
        {
            object row = template.GetType().GetMethod("Clone").Invoke(template, null);
            object fact = row.GetType().GetField(kind == 3 ? "departure" : "fact").GetValue(row);
            if (kind < 4)
            {
                string character = "qa:benchmark-actor:" + i; Set(fact, "characterId", character);
                if (kind == 3) Set(fact, "operationId", "visitor-exit:" + character + ":1");
            }
            else Set(fact, "operationId", "qa:benchmark-operation:" + i);
            if (kind == 5) { Set(fact, "terminalRevision", (long)i + 1); Set(fact, "auditId", "qa:benchmark-audit:" + i); }
            Set(row, "publicationKey", "qa:benchmark-key:" + i); Set(row, "publicationId", "qa:benchmark-published:" + i); list.Add(row);
        }
        if (kind == 5) Set(saved, "nextRevision", (long)count + 1);
        c.Restore(saved); CheckCount(c.Owner, 0); Check(Rows(c.Owner).Cast<object>().Count() == count, "Benchmark history size differs."); return c;
    }

    private static object Field(object owner, string name) => owner.GetType().GetField(name, Private).GetValue(owner);
    private static void Set(object owner, string name, object value) => owner.GetType().GetField(name).SetValue(owner, value);
    private static IEnumerable Rows(object owner) => owner.GetType().GetField("rows", Private) != null
        ? ((IDictionary)Field(owner, "rows")).Values : (IEnumerable)Field(owner, "state").GetType().GetField("observations").GetValue(Field(owner, "state"));
    private static int Pending(object owner) => Rows(owner).Cast<object>().Count(row => (bool)row.GetType().GetField("pending").GetValue(row));
    private static void CheckCount(object owner, int expected) => Check((int)Field(owner, "pendingCount") == expected && Pending(owner) == expected, owner.GetType().Name + ": pending count differs from owned rows");
    private static void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
    private static void WaitUntilDue(IEnumerable<Case> cases)
    {
        long minimum = cases.Min(c => ((Stopwatch)Field(c.Owner, "retryClock")).ElapsedMilliseconds);
        if (minimum <= 1000) System.Threading.Thread.Sleep((int)(1005 - minimum));
    }

    private enum Mode { Delivered, Uncertain, Rejected, Throw, Discard }
    private sealed class Case : IDisposable
    {
        internal int Kind, Sequence; internal object Owner; internal Spy Spy = new(); internal bool AllowRollback = true;
        internal Action<int> PublishCore; internal Action RetainRollback;
        internal string Name => Owner.GetType().Name;
        internal void Publish(Mode mode) { Spy.Behavior = mode; PublishCore(++Sequence); }
        internal void Tick() => ((VContainer.Unity.ITickable)Owner).Tick();
        internal object Capture() => Owner.GetType().GetMethod("Capture").Invoke(Owner, null);
        internal void Restore(object saved) => Owner.GetType().GetMethod("Restore").Invoke(Owner, new[] { saved });
        internal bool Recover() { object[] args = { null }; return (bool)Owner.GetType().GetMethod("RecoverPending").Invoke(Owner, args); }
        public void Dispose() => Spy.Dispose();
    }

    private static Case Create(int kind)
    {
        var c = new Case { Kind = kind }; var spy = c.Spy;
        if (kind == 0)
        {
            var r = new CharacterSkillAcquisitionPublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { var f = Skill(n); string id = f.Snapshot().characterId; Check(r.TryBegin(id, out _), "Skill begin failed.");
                Check(spy.TryReserve(f, out var lease, out _), "Skill reserve failed."); try { r.PublishApplied(f, lease); } finally { r.End(id); spy.Cancel(lease); } };
            c.RetainRollback = () => { Check(r.TryBegin("qa:rollback", out _), "Skill rollback begin failed."); r.RetainRollback("qa:rollback", () => c.AllowRollback); r.End("qa:rollback"); };
        }
        else if (kind == 1)
        {
            var r = new CharacterTraitInferencePublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { var f = Inference(n); string id = f.Snapshot().characterId; Check(r.TryBegin(id, out _), "Inference begin failed.");
                Check(spy.TryReserve(f, out var lease, out _), "Inference reserve failed."); try { r.PublishApplied(f, lease); } finally { r.End(id); spy.Cancel(lease); } };
            c.RetainRollback = () => { Check(r.TryBegin("qa:rollback", out _), "Inference rollback begin failed."); r.RetainRollback("qa:rollback", () => c.AllowRollback); r.End("qa:rollback"); };
        }
        else if (kind == 2)
        {
            var r = new CharacterTraitReactionPublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { var f = Reaction(n); string id = f.Snapshot().characterId; Check(r.TryBegin(id, out _), "Reaction begin failed.");
                Check(spy.TryReserve(f, out var lease, out _), "Reaction reserve failed."); try { r.PublishApplied(f, lease); } finally { r.End(id); spy.Cancel(lease); } };
            c.RetainRollback = () => { Check(r.TryBegin("qa:rollback", out _), "Reaction rollback begin failed."); r.RetainRollback("qa:rollback", () => c.AllowRollback); r.End("qa:rollback"); };
        }
        else if (kind == 3)
        {
            var r = new VisitorExitPublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { Check(r.TryPrepare(Departure(n), out var p, out _), "Departure prepare failed."); using (p) { p.SetRollback(() => c.AllowRollback); p.PublishApplied(); } };
            c.RetainRollback = () => c.Publish(Mode.Rejected);
        }
        else if (kind == 4)
        {
            var r = new SocialInteractionPublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { Check(r.TryPrepare(Social(n), out var p, out _), "Social prepare failed."); using (p) { p.SetRollback(() => c.AllowRollback); p.PublishApplied(1f); } };
            c.RetainRollback = () => c.Publish(Mode.Rejected);
        }
        else
        {
            var r = new MemoryErasurePublicationRuntime(spy, spy); c.Owner = r;
            c.PublishCore = n => { string operation = "qa:erasure:" + n; Check(r.TryBegin(operation, out long revision, out _), "Erasure begin failed.");
                var fact = new MemoryErasureTerminalFact(new MemoryErasureTerminalFactData { terminalRevision = revision, status = MemoryErasureSealUseStatus.Succeeded,
                    operationId = operation, auditId = "qa:audit:" + n, characterId = "qa:character", characterDisplayName = "QA", traitInstanceId = "qa:trait",
                    traitDisplayName = "QA", combinationId = "qa:combination", moduleIds = new[] { "qa:module" }, physicalCommitId = "qa:commit", committedRevision = 1 });
                Check(spy.TryStage(fact, out var stage, out _), "Erasure stage failed.");
                try { r.RetainPrepared(fact, stage); if (spy.Behavior == Mode.Discard) r.DiscardPrepared(revision); else r.CommitApplied(revision, stage); }
                finally { r.End(operation); stage.Cancel(); } };
            c.RetainRollback = () => { Check(r.TryBegin("qa:rollback", out _, out _), "Erasure rollback begin failed."); r.RetainRollback("qa:rollback", () => c.AllowRollback); r.End("qa:rollback"); };
        }
        return c;
    }

    private static CharacterSkillAcquiredFact Skill(int n) => new(new CharacterSkillAcquiredFactData { characterId = "qa:skill-actor:" + n,
        characterDisplayName = "QA", afterRevision = 1, unlockLevel = 1, absoluteDay = 1,
        skill = new CharacterSkillInstance { id = "qa:skill", ruleId = "qa:rule", presentationId = "qa:presentation", displayName = "QA",
            formulaVersion = 1, kind = CharacterSkillKind.Passive, modules = new() { new() { moduleId = "qa:module", variantId = "qa:variant" } },
            formulaCapabilities = new() { new() { capabilityId = "qa:capability" } } } });
    private static CharacterTraitInferredFact Inference(int n) => new(new CharacterTraitInferredFactData { characterId = "qa:inference-actor:" + n,
        characterDisplayName = "QA", auditId = "qa:audit", requestKey = "qa:request", candidatePacketHash = "qa:packet", beforeRevision = 1,
        registeredRevision = 1, afterRevision = 2, trait = new CharacterAcquiredTraitInstanceState { instanceId = "qa:trait", displayName = "QA",
            acceptedRevision = 2, selectionAuditId = "qa:audit", originatingRequestKey = "qa:request", candidatePacketHash = "qa:packet", moduleIds = new() { "qa:module" } } });
    private static CharacterTraitReactionFact Reaction(int n) => new(new CharacterTraitReactionFactData { characterId = "qa:reaction-actor:" + n,
        characterDisplayName = "QA", traitInstanceId = "qa:trait", reactionId = "qa:reaction", afterRevision = 1, absoluteDay = 1,
        action = CharacterAcquiredTraitReactionAction.ApplyMoodImpulse, requestedValue = 1f, appliedValue = 1f, moodBefore = 50f, moodAfter = 51f,
        beforeLevel = 1, afterLevel = 1, durationDays = 1, beforeTriggerDay = -1, afterDailyCount = 1, afterTotalCount = 1 });
    private static VisitorDepartureFact Departure(int n)
    {
        string character = "qa:visitor:" + n;
        return new(new VisitorDepartureFactData { operationId = "visitor-exit:" + character + ":1", ownerRevision = 1, characterId = character,
            characterDisplayName = "QA", absoluteDay = 1, terminalKind = VisitorDepartureTerminalKind.Departed,
            lifecycleBefore = CharacterLifecycleState.Active, lifecycleAfter = CharacterLifecycleState.Despawned,
            visitingBefore = true, visitCountAfter = 1, sourceMacro = "qa:exit", handoffKind = "none" });
    }
    private static SocialInteractionFact Social(int n) => new(new SocialInteractionFactData { kind = SocialInteractionKind.Conflict,
        operationId = "qa:social:" + n, actorId = "qa:social-actor", targetId = "qa:social-target", actorName = "QA", targetName = "QA target",
        absoluteDay = 1, conflictId = "qa:conflict", severity = 1f, origin = CharacterCommandOrigin.Autonomous }, true);

    private sealed class Spy : IDomainFactPublisher, IDomainFactStagingPublisher, IDomainFactRecoveryPublisher, IDisposable
    {
        internal Mode Behavior; internal int ReplayCalls; private int sequence;
        private readonly DomainFactDispatcher dispatcher = new(); private readonly HashSet<Type> bound = new();
        private string NextKey() => "qa:publication:" + ++sequence;
        public bool TryReserve<T>(in T fact, out DomainFactLease lease, out string failure)
        { if (bound.Add(typeof(T))) dispatcher.Subscribe(typeof(T).FullName, new ReservationObserver<T>(this)); return dispatcher.TryReserve(fact, out lease, out failure); }
        public DomainFactDelivery Publish<T>(in DomainFactLease lease, in T fact) => Delivery(lease.PublicationKey);
        public bool PublishBatch(IReadOnlyList<DomainFactEmission> facts, DomainFactDelivery[] results, out string failure) => throw new NotSupportedException();
        public DomainFactDelivery Replay<T>(in T fact) => Delivery(NextKey());
        public void Cancel(in DomainFactLease lease) => dispatcher.Cancel(lease);
        public bool TryStage<T>(in T fact, out IDomainFactStage stage, out string failure) { stage = new Stage(this, NextKey()); failure = string.Empty; return true; }
        public bool ReplayBatch(IReadOnlyList<DomainFactReplay> facts, DomainFactDelivery[] results, out string failure)
        { ReplayCalls++; for (int i = 0; i < facts.Count; i++) results[i] = Delivery(facts[i].PublicationKey); failure = Behavior == Mode.Delivered ? string.Empty : "qa:pending"; return Behavior == Mode.Delivered; }
        private DomainFactDelivery Delivery(string key) => Behavior switch { Mode.Throw => throw new InvalidOperationException("qa:publication-precommit"),
            Mode.Rejected => DomainFactDelivery.Reject("qa:rejected"), Mode.Uncertain => DomainFactDelivery.Uncertain("qa:uncertain"),
            _ => new DomainFactDelivery(DomainFactDeliveryPhase.Delivered, key, "qa:published", new string('a', 64), string.Empty) };
        public void Dispose() => dispatcher.Dispose();
        private sealed class Reservation : IDomainFactReservedIdentity { public string PublicationKey { get; } public Reservation(string key) => PublicationKey = key; }
        private sealed class ReservationObserver<T> : IDurableDomainFactObserver<T>
        {
            private readonly Spy owner; internal ReservationObserver(Spy owner) => this.owner = owner;
            public bool TryReserve(in T fact, out object reservation, out string failure) { reservation = new Reservation(owner.NextKey()); failure = string.Empty; return true; }
            public bool TryPrepare(in T fact, object reservation, out IDomainFactPreparedPublication prepared, out string failure) => throw new NotSupportedException();
            public DomainFactDelivery Replay(in T fact) => throw new NotSupportedException(); public void Cancel(object reservation) { }
        }
        private sealed class Stage : IDomainFactStage
        {
            private readonly Spy owner; internal Stage(Spy owner, string key) { this.owner = owner; OperationKey = key; }
            public string OperationKey { get; } public long OwnerRevision => 1; public bool IsReplay => false; public bool IsActive { get; private set; } = true;
            public DomainFactDelivery Commit() { IsActive = false; return owner.Delivery(OperationKey); } public void Cancel() => IsActive = false;
        }
    }
}
#endif
