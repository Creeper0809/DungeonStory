#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class AcquiredContextLineageVerifier
{
    internal const string Prefix = "Audit.AcquiredContextLineage.";
    internal static readonly string[] Shapes = { "PendingWarm", "PendingCold", "ActiveWarm", "ActiveCold", "ClonePending", "CloneActive", "ProjectionPending", "ProjectionActive" };
    internal static readonly string[] Names = Shapes.SelectMany(s => new[] { Prefix + s + ".Before", Prefix + s + ".After" }).ToArray();
    private static readonly ProfilerMarker[] Markers = Names.Select(s => new ProfilerMarker(s)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Methods = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo Identity = typeof(CharacterAcquiredTraitPendingRequestState).GetField("effectContextReadIdentity", Fields);
    private static long consumed;

    private sealed class Input
    {
        internal CharacterAcquiredTraitAggregateState State;
        internal CharacterNarrativeLedger Ledger;
        internal CharacterAcquiredTraitSettingsSO Settings;
        internal CharacterAcquiredTraitModuleSO[] Modules;
        internal bool Active;
        internal CharacterAcquiredTraitPendingRequestState Request => State.pendingRequests[0];
        internal Input Copy() => new() { State = State.Clone(), Ledger = Ledger?.Clone(), Settings = Settings, Modules = Modules, Active = Active };
    }

    internal static JObject VerifyControlled()
    {
        var seeds = Inputs(); var seed = seeds.Single(i => !i.Active);
        var copyEvidence = new JArray();
        foreach (var input in seeds)
        {
            var copy = input.Copy(); var jsonCopy = input.Copy();
            jsonCopy.Ledger = JsonConvert.DeserializeObject<CharacterNarrativeLedger>(JsonConvert.SerializeObject(input.Ledger));
            var jsonIssues = Validate(false, 2, jsonCopy, jsonCopy.Modules);
            for (int mode = 0; mode < 3; mode++)
                Require(Validate(false, mode, copy, copy.Modules).Count == 0 && Validate(true, mode, copy, copy.Modules).Count == 0,
                    "An authoritative stored fixture copy is invalid before mutation: " + (input.Active ? "Active" : "Pending") + ":" + mode);
            copyEvidence.Add(new JObject { ["fixture"] = input.Active ? "Active" : "Pending", ["original_fact_count"] = input.Ledger.facts.Count,
                ["authoritative_clone_fact_count"] = copy.Ledger.facts.Count, ["json_copy_fact_count"] = jsonCopy.Ledger.facts.Count,
                ["json_copy_issues"] = JArray.FromObject(jsonIssues), ["all_three_modes_both_variants_valid"] = true });
        }
        var mutations = ((IEnumerable<(string Name, Action<CharacterAcquiredTraitPendingRequestState> Change)>)typeof(PendingContextReadOptimizationVerifier).GetMethod("Mutations", Methods).Invoke(null, new object[] { seed.Request.publicContext })).ToArray();
        Require(mutations.Length == 63, "Raw context guard inventory changed.");
        int comparisons = 0, errors = 0, misses = 0, hits = 0; var labels = new JArray();
        foreach (Input input in seeds)
        {
            for (int mode = 0; mode < 3; mode++) for (int repeat = 0; repeat < 3; repeat++) Compare(input.Copy(), mode);
            Warm(input); var copy = input.Copy();
            var read = CharacterAcquiredTraitPendingContextRead.Create(copy.State);
            Require(read.TryRestoreValidatedContext(copy.Request) && read.TryGetSemanticHash(copy.Request, out string hash) && hash == copy.Request.publicContext.semanticHash, "A detached Clone missed an exact successful context proof."); hits++;
            string owner = JsonConvert.SerializeObject(input.State), beforeJson = JsonConvert.SerializeObject(copy.Request), beforeUnity = JsonUtility.ToJson(copy.Request);
            Require(ReferenceEquals(input.Request.EffectContextReadIdentity, copy.Request.EffectContextReadIdentity) && !ReferenceEquals(input.Request.publicContext, copy.Request.publicContext), "Clone did not share only the private lineage token.");
            copy.Request.publicContext.publicFacts[0].text += "changed";
            Require(owner == JsonConvert.SerializeObject(input.State) && !read.TryGetSemanticHash(copy.Request, out _), "Clone mutation escaped ownership or reused the local proof.");
            copy = input.Copy(); Warm(copy);
            Require(beforeJson == JsonConvert.SerializeObject(copy.Request) && beforeUnity == JsonUtility.ToJson(copy.Request), "Read metadata changed JSON/Unity serialization.");
            var oldPending = JsonConvert.DeserializeObject<AcquiredContextLineageB62Pending>(beforeJson);
            Require(JsonConvert.SerializeObject(oldPending.Clone()) == JsonConvert.SerializeObject(copy.Request.Clone()), "Public pending Clone fields/normalization changed.");
            var restored = JsonConvert.DeserializeObject<CharacterAcquiredTraitPendingRequestState>(beforeJson);
            Require(Identity.GetValue(restored) == null && !ReferenceEquals(restored.EffectContextReadIdentity, input.Request.EffectContextReadIdentity), "Serialized state retained a private lineage token.");
            var restoredRead = CharacterAcquiredTraitPendingContextRead.Create(new() { pendingRequests = new() { restored } });
            Require(!restoredRead.TryRestoreValidatedContext(restored), "A fresh deserialized lineage inherited another request's proof."); misses++;
        }
        foreach (var mutation in mutations)
        {
            Warm(seed); var changed = seed.Copy(); var read = CharacterAcquiredTraitPendingContextRead.Create(changed.State);
            mutation.Change(changed.Request);
            Require(!read.TryRestoreValidatedContext(changed.Request), "Cross-clone cache accepted raw mutation: " + mutation.Name); misses++; labels.Add(mutation.Name);
            for (int mode = 0; mode < 3; mode++) Compare(seed.Copy(), mode, initial: input => mutation.Change(input.Request));
            for (int mode = 1; mode < 3; mode++) Compare(seed.Copy(), mode, input => mutation.Change(input.Request));
        }
        foreach (Action<Input> mutation in new Action<Input>[] {
            i => i.State.revision = -1, i => i.Ledger = null, i => i.Settings = null,
            i => i.Request.requestId += "changed", i => i.Request.requestKey += "changed",
            i => i.Request.registeredRevision++, i => i.Request.ownerBinding = null,
            i => i.Request.candidatePacketHash = "changed", i => i.Request.submissionAuditId = "",
            i => i.State.pendingRequests.Add(i.Request.Clone()),
            i => { i.Request.publicContextVersion = 0; i.Request.publicContext = null; },
            i => i.Request.publicContext = null,
            i => i.Request.publicContext.entities.Add(null),
            i => i.Request.publicContext.entities = new CallbackList<NarrativePublicEntitySnapshot>(i.Request.publicContext.entities),
            i => i.Request.evidenceFactIds = new CallbackList<string>(i.Request.evidenceFactIds) })
        {
            for (int mode = 0; mode < 3; mode++) Compare(seed.Copy(), mode, initial: mutation);
        }
        for (int mode = 1; mode < 3; mode++) Compare(seed.Copy(), mode, null, true);
        // Exact equal replacements can cross the lineage; per-call bindings still reject a later replacement.
        var equal = seed.Copy(); Warm(equal); equal.Request.publicContext = equal.Request.publicContext.Clone();
        var equalRead = CharacterAcquiredTraitPendingContextRead.Create(equal.State);
        Require(equalRead.TryRestoreValidatedContext(equal.Request), "Equal complete context replacement missed the lineage proof."); hits++;
        equal.Request.publicContext = equal.Request.publicContext.Clone();
        Require(!equalRead.TryGetSemanticHash(equal.Request, out _), "A bound local read ignored context reference replacement.");
        foreach (Input input in seeds)
        {
            string before = JsonConvert.SerializeObject(input.State);
            Require(SourceView(AcquiredContextLineageB62Projection.Project(input.State, input.Ledger, input.Settings, input.Modules)) == SourceView(CharacterAcquiredTraitEffectSourceProjection.Project(input.State, input.Ledger, input.Settings, input.Modules)), "Full acquired effect projection changed."); comparisons++;
            Require(before == JsonConvert.SerializeObject(input.State), "Full projection changed its input.");
        }
        var weak = MakeWeak(seed);
        for (int attempt = 0; attempt < 4 && weak.Any(w => w.IsAlive); attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Require(weak.All(w => !w.IsAlive), "Weak lineage retained its request, token, slot or immutable material after retirement.");
        var structure = CacheStructure(seed);
        return new JObject { ["status"] = "PASS_ACQUIRED_CONTEXT_LINEAGE_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = errors,
            ["raw_mutations"] = mutations.Length, ["mutation_labels"] = labels, ["direct_cache_misses"] = misses, ["direct_cache_hits"] = hits,
            ["all_raw_values_checked_across_clones"] = true, ["other_validator_issues_callbacks_and_order_equal"] = true,
            ["public_clone_and_JSON_Unity_serialization_equal"] = true, ["local_late_reference_guard_preserved"] = true,
            ["weak_token_slot_request_and_material_retired"] = true, ["no_full_material_or_owner_in_cache_proof"] = true,
            ["cache_structure"] = structure, ["fixture_copy_evidence"] = copyEvidence, ["valid_copy_gates"] = 12, ["allocationMeasured"] = false };

        void Compare(Input input, int mode, Action<Input> callback = null, bool fault = false, Action<Input> initial = null)
        {
            Warm(input); var a = input.Copy(); var b = input.Copy(); initial?.Invoke(a); initial?.Invoke(b); string owner = JsonConvert.SerializeObject(b.State);
            var oldLog = new List<string>(); var newLog = new List<string>();
            string expected = Capture(() => JsonConvert.SerializeObject(Validate(false, mode, a, Enumerate(a, oldLog))));
            string actual = Capture(() => JsonConvert.SerializeObject(Validate(true, mode, b, Enumerate(b, newLog))));
            Require(expected == actual && oldLog.SequenceEqual(newLog), "B62/current validator issues/failure/callback order differed.\n" + expected + "\n" + actual); comparisons++; if (expected.StartsWith("error:")) errors++;
            if (callback == null) Require(owner == JsonConvert.SerializeObject(b.State), "Validation changed public input fields.");
            IEnumerable<CharacterAcquiredTraitModuleSO> Enumerate(Input candidate, List<string> log)
            {
                log.Add("begin"); callback?.Invoke(candidate); if (fault) throw new InvalidOperationException("qa:lineage-module-enumeration");
                foreach (var module in candidate.Modules) { log.Add(module?.ModuleId ?? "null"); yield return module; }
                log.Add("end");
            }
        }
    }

    internal static JObject VerifyActual(IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector projector)
    {
        var result = VerifyControlled(); result["status"] = "PASS_ACQUIRED_CONTEXT_LINEAGE_ACTUAL";
        Actual(result, actors, projector); result["tail_cpu"] = Tails(Inputs()); return result;
    }
    internal static JObject VerifyPopulation(IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector projector)
    {
        var result = new JObject { ["status"] = "PASS_ACQUIRED_CONTEXT_LINEAGE_POPULATION" }; Actual(result, actors, projector); return result;
    }
    private static void Actual(JObject result, IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector projector)
    {
        var content = (IGameContentDefinitionSource)projector.GetType().GetField("content", Fields).GetValue(projector);
        int eligible = 0, comparisons = 0; var counts = new JArray();
        foreach (var actor in actors)
        {
            if (actor?.Progression == null) continue;
            var state = actor.Progression.CaptureAcquiredTraitState();
            if (state.pendingRequests?.Count != 1 || state.pendingRequests[0]?.publicContextVersion != 1) continue;
            string owner = JsonConvert.SerializeObject(state);
            var input = new Input { State = state, Ledger = actor.Progression.CaptureNarrativeLedgerForAcquiredEffects(state), Settings = content.GetAll<CharacterAcquiredTraitSettingsSO>().Where(s => s != null).Single(), Modules = content.GetAll<CharacterAcquiredTraitModuleSO>().ToArray() };
            counts.Add(state.pendingRequests[0].publicContext.publicFacts.Count);
            for (int repeat = 0; repeat < 3; repeat++) for (int mode = 0; mode < 3; mode++)
            { Require(JsonConvert.SerializeObject(Validate(false, mode, input, input.Modules)) == JsonConvert.SerializeObject(Validate(true, mode, input, input.Modules)), "Actual actor's validator changed."); comparisons++; }
            Require(SourceView(AcquiredContextLineageB62Projection.Project(state, input.Ledger, input.Settings, input.Modules)) == SourceView(CharacterAcquiredTraitEffectSourceProjection.Project(state, input.Ledger, input.Settings, input.Modules)), "Actual acquired effects changed."); comparisons++;
            Require(owner == JsonConvert.SerializeObject(actor.Progression.CaptureAcquiredTraitState()), "Actual actor owner changed.");
            if (++eligible == 8) break;
        }
        result["actors_seen"] = actors.Count; result["actual_eligible_actors"] = eligible; result["actual_comparisons"] = comparisons; result["actual_fact_counts"] = counts; result["actual_owners_unchanged"] = true;
    }

    internal static Action CreateRawProbe()
    {
        Input[] seeds = Inputs(); var cloneInputs = seeds.Select(i => JsonConvert.DeserializeObject<AcquiredContextLineageB62Pending>(JsonConvert.SerializeObject(i.Request))).ToArray();
        foreach (Input input in seeds) Warm(input);
        bool reverse = false;
        return () => {
            for (int shape = 0; shape < Shapes.Length; shape++)
            {
                Input input = seeds[shape is 2 or 3 or 5 or 7 ? 1 : 0]; Input[] a, b;
                using (Setup.Auto()) { a = Prepare(input, shape, 5); b = Prepare(input, shape, 5); Measure(false, shape, input, cloneInputs[input.Active ? 1 : 0], Prepare(input, shape, 1)); Measure(true, shape, input, cloneInputs[input.Active ? 1 : 0], Prepare(input, shape, 1)); }
                if (reverse) { Run(true, b); Run(false, a); } else { Run(false, a); Run(true, b); }
                void Run(bool current, Input[] data) { using (Markers[shape * 2 + (current ? 1 : 0)].Auto()) Measure(current, shape, input, cloneInputs[input.Active ? 1 : 0], data); }
            }
            reverse = !reverse;
        };
    }
    private static JObject Tails(Input[] seeds)
    {
        var result = new JObject();
        for (int shape = 0; shape < Shapes.Length; shape++)
        {
            Input input = seeds[shape is 2 or 3 or 5 or 7 ? 1 : 0]; Warm(input);
            var oldPending = JsonConvert.DeserializeObject<AcquiredContextLineageB62Pending>(JsonConvert.SerializeObject(input.Request));
            for (int warm = 0; warm < 64; warm++) { Measure(false, shape, input, oldPending, Prepare(input, shape, 1)); Measure(true, shape, input, oldPending, Prepare(input, shape, 1)); }
            var rows = new JArray();
            for (int sample = 0; sample < 512; sample++)
            {
                Input[] a = Prepare(input, shape, 1), b = Prepare(input, shape, 1);
                for (int turn = 0; turn < 2; turn++)
                {
                    bool current = (turn == 0) == ((sample & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
                    Measure(current, shape, input, oldPending, current ? b : a); long elapsed = Stopwatch.GetTimestamp() - start;
                    rows.Add(new JObject { ["pair"] = sample, ["variant"] = current ? "lineage" : "b62", ["calls"] = 1, ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
                }
            }
            result[Shapes[shape]] = rows;
        }
        return result;
    }
    private static Input[] Prepare(Input input, int shape, int count)
    {
        var result = new Input[count];
        for (int i = 0; i < count; i++) { result[i] = input.Copy(); if (shape is 1 or 3) Identity.SetValue(result[i].Request, null); }
        return result;
    }
    private static void Measure(bool current, int shape, Input seed, AcquiredContextLineageB62Pending oldPending, Input[] inputs)
    {
        foreach (var input in inputs)
        {
            if (shape is 4 or 5) { consumed += current ? seed.Request.Clone().evidenceFactIds.Count : oldPending.Clone().evidenceFactIds.Count; }
            else if (shape is 6 or 7) { consumed += (current ? CharacterAcquiredTraitEffectSourceProjection.Project(input.State, input.Ledger, input.Settings, input.Modules) : AcquiredContextLineageB62Projection.Project(input.State, input.Ledger, input.Settings, input.Modules)).Count; }
            else { var issues = Validate(current, 2, input, input.Modules); if (issues.Count != 0) throw new InvalidOperationException("Measured stored input invalid: " + Shapes[shape] + " current=" + current + " issues=" + JsonConvert.SerializeObject(issues)); consumed += issues.Count + input.State.pendingRequests.Count; }
        }
    }

    private static void Warm(Input input)
    {
        var read = CharacterAcquiredTraitPendingContextRead.Create(input.State);
        if (read == null || input.Request.publicContext == null) return;
        try { read.RestoreContext(input.Request); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
    }
    private static IReadOnlyList<CharacterAcquiredTraitValidationIssue> Validate(bool current, int mode, Input input, IEnumerable<CharacterAcquiredTraitModuleSO> modules)
    {
        if (mode == 0) return current ? CharacterAcquiredTraitStateValidator.ValidatePersistentState(input.State, input.Ledger) : AcquiredContextLineageB62Validator.ValidatePersistentState(input.State, input.Ledger);
        if (mode == 1) return current ? CharacterAcquiredTraitStateValidator.ValidateWithDefinitions(input.State, input.Ledger, input.Settings, modules) : AcquiredContextLineageB62Validator.ValidateWithDefinitions(input.State, input.Ledger, input.Settings, modules);
        return current ? CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(input.State, input.Ledger, input.Settings, modules, out _) : AcquiredContextLineageB62Validator.ValidateForEffectProjection(input.State, input.Ledger, input.Settings, modules, out _);
    }
    private static Input[] Inputs()
    {
        var raw = (Array)typeof(PendingContextReadOptimizationVerifier).GetMethod("Inputs", Methods).Invoke(null, null);
        return raw.Cast<object>().Select(value => new Input { State = Field<CharacterAcquiredTraitAggregateState>(value, "State"), Ledger = Field<CharacterNarrativeLedger>(value, "Ledger"), Settings = Field<CharacterAcquiredTraitSettingsSO>(value, "Settings"), Modules = Field<CharacterAcquiredTraitModuleSO[]>(value, "Modules"), Active = Field<bool>(value, "Active") }).OrderBy(i => i.Active).ToArray();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] MakeWeak(Input seed)
    {
        Input input = seed.Copy(); Identity.SetValue(input.Request, null);
        var material = input.Request.RestorePublicContext(); var read = CharacterAcquiredTraitPendingContextRead.Create(input.State); read.RestoreContext(input.Request);
        object token = input.Request.EffectContextReadIdentity, slot = Slot(token);
        var clone = input.Request.Clone();
        Require(ReferenceEquals(token, clone.EffectContextReadIdentity), "Clone lost the weak lineage.");
        return new[] { new WeakReference(token), new WeakReference(slot), new WeakReference(input.Request), new WeakReference(material), new WeakReference(clone) };
    }
    private static JObject CacheStructure(Input seed)
    {
        Warm(seed); object slot = Slot(seed.Request.EffectContextReadIdentity); object proof = slot.GetType().GetField("proof", Fields).GetValue(slot);
        var fields = proof.GetType().GetFields(Fields);
        Require(fields.Length == 4 && fields.All(f => f.IsInitOnly) && fields.All(f => f.FieldType == typeof(NarrativePublicContextMaterialSnapshot) || f.FieldType == typeof(string) || f.FieldType == typeof(string[])), "Cached proof retains an owner/request/material or writable extra state.");
        return new JObject { ["proof_fields"] = new JArray(fields.Select(f => f.Name + ":" + f.FieldType.Name)), ["all_proof_fields_readonly"] = true, ["one_proof_per_weak_lineage"] = true, ["public_pending_private_pointer_added"] = true, ["exact_retained_bytes_measured"] = false };
    }
    private static object Slot(object token)
    {
        object table = typeof(CharacterAcquiredTraitPendingContextRead).GetField("ContextProofs", Methods).GetValue(null); var args = new[] { token, null };
        Require((bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args), "Expected weak proof slot is absent."); return args[1];
    }
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, Fields).GetValue(value);
    private static string SourceView(IReadOnlyList<IGameplayEffectSource> sources) => JsonConvert.SerializeObject(sources.Select(s => new { s.SourceRef, effects = s.Effects.Select(b => new { b.bindingId, bits = BitConverter.SingleToInt32Bits(b.value), definition = b.definition?.EffectId, condition = b.condition?.ConditionId }) }));
    private static string Capture(Func<string> work) { try { return "value:" + work(); } catch (Exception e) { return "error:" + e.GetType().FullName + "|" + e.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private sealed class CallbackList<T> : List<T>, IReadOnlyList<T>
    {
        internal CallbackList(IEnumerable<T> values) : base(values) { }
        int IReadOnlyCollection<T>.Count => throw new InvalidOperationException("qa:lineage-custom-count");
        T IReadOnlyList<T>.this[int index] => throw new InvalidOperationException("qa:lineage-custom-indexer");
    }
}
#endif
