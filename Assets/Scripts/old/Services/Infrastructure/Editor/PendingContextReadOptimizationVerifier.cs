#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class PendingContextReadOptimizationVerifier
{
    internal const string Prefix = "Audit.PendingContextRead.";
    internal static readonly string[] Names = { Prefix + "Pending.Before", Prefix + "Pending.After", Prefix + "Active.Before", Prefix + "Active.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(name => new ProfilerMarker(name)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private static long consumed;

    internal static JObject VerifyControlled()
    {
        Inventory<NarrativePublicContextMaterialSnapshot>("schemaVersion profileId subjectId subjectKind cultureStyleId requireCharacterFact requireMotif entities publicFacts events backgroundFactIds relationshipFactIds memoryFactIds priorHistoryFactIds selectionPolicyId availableFactCount omittedFactCount motifs semanticHash");
        Inventory<NarrativePublicEntitySnapshot>("entityId kind displayName");
        Inventory<NarrativePublicFactSnapshot>("factId domain originalFactId sourceSubjectId subjectId text priority category outcome hasLastDay lastDay hasCount count hasMilestoneCount milestoneCount totalValueDecimal");
        Inventory<NarrativePublicEventSnapshot>("factId evidenceId actorId targetId eventType outcome hasDay day count hasGeneration generation");
        Inventory<NarrativePublicMotifSnapshot>("stableId label priority");
        var inputs = Inputs(); var seed = inputs.Single(input => !input.Active);
        foreach (var input in inputs)
        {
            var copy = input.Copy();
            Require(Validate(false, 2, copy, copy.Modules).Count == 0 && Validate(true, 2, copy, copy.Modules).Count == 0,
                "Stored pending-context fixture copy must be valid before fault/mutation comparisons.");
        }
        int comparisons = 0, errors = 0, direct = 0;
        var labels = new JArray(); var changes = Mutations(seed.State.pendingRequests[0].publicContext).ToArray();
        foreach (var change in changes)
        {
            var input = seed.Copy(); var request = input.State.pendingRequests[0];
            var material = request.RestorePublicContext(); var read = CharacterAcquiredTraitPendingContextRead.Create(input.State);
            Require(read != null, "V1 single request did not receive a local read.");
            read.Remember(request, material);
            Require(read.TryGetSemanticHash(request, out var held) && held == material.SemanticHash, "Unchanged complete input did not reuse its exact semantic hash.");
            string before = JsonConvert.SerializeObject(material.CaptureSnapshot());
            change.Change(request);
            Require(!read.TryGetSemanticHash(request, out _), "Raw mutation reused stale context: " + change.Name);
            Require(before == JsonConvert.SerializeObject(material.CaptureSnapshot()), "Raw mutation changed held immutable material.");
            direct++; labels.Add(change.Name);
            Check(null, input => change.Change(input.State.pendingRequests[0]));
            Check(input => change.Change(input.State.pendingRequests[0]), null);
        }
        Check();
        foreach (var input in inputs) CompareStable(input);
        foreach (Action<Input> mutation in new Action<Input>[] {
            input => input.State = null,
            input => input.State.revision = -1,
            input => input.State.pendingRequests = null,
            input => input.State.pendingRequests.Add(null),
            input => input.State.pendingRequests.Add(input.State.pendingRequests[0].Clone()),
            input => input.State.pendingRequests[0].publicContextVersion = 0,
            input => input.State.pendingRequests[0].publicContextVersion = 2,
            input => input.State.pendingRequests[0].publicContext = null,
            input => input.State.pendingRequests[0].requestKey += "changed",
            input => input.State.pendingRequests[0].requestId += "changed",
            input => input.State.pendingRequests[0].registeredRevision++,
            input => input.State.pendingRequests[0].ownerBinding = null,
            input => input.Ledger = null,
            input => input.Settings = null,
            input => input.Modules = input.Modules.Concat(new CharacterAcquiredTraitModuleSO[] { null }).ToArray() })
        { Check(mutation); Check(null, mutation); }
        Check(null, input => input.State.pendingRequests[0] = input.State.pendingRequests[0].Clone());
        Check(null, input => input.State.pendingRequests[0].publicContext = input.State.pendingRequests[0].publicContext.Clone());
        Check(input => { input.State.pendingRequests[0].publicContextVersion = 0; input.State.pendingRequests[0].publicContext = null; });
        Check(null, null, true);
        Check(null, input => input.State.pendingRequests[0].publicContext.semanticHash = "changed", true);

        // Equal replacement rows remain reusable, but custom collection code is never called by the proof.
        var equal = seed.Copy(); var equalRequest = equal.State.pendingRequests[0]; var equalMaterial = equalRequest.RestorePublicContext();
        var equalRead = CharacterAcquiredTraitPendingContextRead.Create(equal.State); equalRead.Remember(equalRequest, equalMaterial);
        var replacement = equalRequest.publicContext.Clone();
        equalRequest.evidenceFactIds = equalRequest.evidenceFactIds.ToList();
        equalRequest.publicContext.entities = replacement.entities; equalRequest.publicContext.publicFacts = replacement.publicFacts;
        equalRequest.publicContext.events = replacement.events; equalRequest.publicContext.motifs = replacement.motifs;
        Require(equalRead.TryGetSemanticHash(equalRequest, out var equalHeld) && equalHeld == equalMaterial.SemanticHash, "Equal detached rows missed value reuse.");
        equalRequest.publicContext.entities = new CallbackList<NarrativePublicEntitySnapshot>(replacement.entities);
        Require(!equalRead.TryGetSemanticHash(equalRequest, out _), "A custom list entered proof comparison.");
        Check(null, input => input.State.pendingRequests[0].publicContext.entities = new CallbackList<NarrativePublicEntitySnapshot>(input.State.pendingRequests[0].publicContext.entities));
        Check(input => input.State.pendingRequests[0].publicContext.entities = new CallbackList<NarrativePublicEntitySnapshot>(input.State.pendingRequests[0].publicContext.entities));

        var nullable = seed.Copy(); var nullableRequest = nullable.State.pendingRequests[0];
        nullableRequest.publicContext.entities.Add(null);
        var nullableMaterial = nullableRequest.RestorePublicContext();
        var nullableRead = CharacterAcquiredTraitPendingContextRead.Create(nullable.State); nullableRead.Remember(nullableRequest, nullableMaterial);
        Require(!nullableRead.TryGetSemanticHash(nullableRequest, out _), "A normalizing clone became a raw proof.");
        Check(input => input.State.pendingRequests[0].publicContext.entities.Add(null));
        Check(null, input => input.State.pendingRequests[0].publicContext.entities.Add(null));
        equalRead.Remember(equalRequest, null);
        Require(!equalRead.TryGetSemanticHash(equalRequest, out _), "Null/failed material retained a successful proof.");
        var legacy = seed.Copy(); legacy.State.pendingRequests[0].publicContextVersion = 0;
        Require(CharacterAcquiredTraitPendingContextRead.Create(legacy.State) == null, "Legacy state allocated a read.");
        var multiple = seed.Copy(); multiple.State.pendingRequests.Add(multiple.State.pendingRequests[0].Clone());
        Require(CharacterAcquiredTraitPendingContextRead.Create(multiple.State) == null, "Multiple requests entered single-request read admission.");

        Require(typeof(CharacterAcquiredTraitPendingContextRead).GetFields(BindingFlags.NonPublic | BindingFlags.Instance).All(f => f.FieldType != typeof(NarrativePublicContextMaterial)), "Local read retains the full material graph.");
        return new JObject { ["status"] = "PASS_PENDING_CONTEXT_READ_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = errors,
            ["raw_mutations"] = direct, ["mutation_labels"] = labels, ["inventory_types"] = 5,
            ["exact_semantic_hash_reused"] = true, ["no_full_material_graph_held"] = true, ["held_material_unchanged"] = true,
            ["equal_rows_reused"] = true, ["custom_lists_rejected_without_indexer_callbacks"] = true,
            ["normalizing_clone_not_admitted"] = true, ["legacy_multiple_null_material_not_admitted"] = true,
            ["module_callback_mutations_faults_and_issue_order_equal"] = true,
            ["stored_active_pending_owners_unchanged"] = true, ["cpu"] = Cpu(inputs), ["tail_cpu"] = TailCpu(inputs), ["allocationMeasured"] = false };

        void Check(Action<Input> initial = null, Action<Input> callback = null, bool failEnumeration = false)
        {
            for (int mode = 0; mode < 3; mode++)
            {
                var first = seed.Copy(); var second = seed.Copy(); initial?.Invoke(first); initial?.Invoke(second);
                var firstLog = new List<string>(); var secondLog = new List<string>();
                string expected = Capture(() => View(Validate(false, mode, first, Enumerate(first, firstLog))));
                string actual = Capture(() => View(Validate(true, mode, second, Enumerate(second, secondLog))));
                Require(expected == actual && firstLog.SequenceEqual(secondLog)
                    && Capture(() => JsonConvert.SerializeObject(first.State)) == Capture(() => JsonConvert.SerializeObject(second.State))
                    && Capture(() => JsonConvert.SerializeObject(first.Ledger)) == Capture(() => JsonConvert.SerializeObject(second.Ledger)), "Pending validation result/order/owner differed in mode " + mode);
                comparisons++; if (expected.StartsWith("error:")) errors++;
                IEnumerable<CharacterAcquiredTraitModuleSO> Enumerate(Input input, List<string> log)
                {
                    log.Add("begin"); callback?.Invoke(input); if (failEnumeration) throw new InvalidOperationException("qa:pending-context-module-enumeration");
                    foreach (var module in input.Modules) { log.Add("module:" + module?.ModuleId); yield return module; }
                    log.Add("end");
                }
            }
        }
        void CompareStable(Input input)
        {
            string state = JsonConvert.SerializeObject(input.State), ledger = JsonConvert.SerializeObject(input.Ledger);
            for (int mode = 0; mode < 3; mode++)
            {
                Require(View(Validate(false, mode, input, input.Modules)) == View(Validate(true, mode, input, input.Modules)), "Stored full validator differed."); comparisons++;
            }
            Require(state == JsonConvert.SerializeObject(input.State) && ledger == JsonConvert.SerializeObject(input.Ledger), "Stable validation changed its inputs.");
        }
    }

    internal static JObject VerifyActual(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var result = VerifyControlled(); var content = services.Resolve<IGameContentDefinitionSource>(); int comparisons = 0, pending = 0;
        foreach (var actor in actors.Take(2))
        {
            var state = actor.Progression.CaptureAcquiredTraitState(); var ledger = actor.Progression.CaptureNarrativeLedgerForAcquiredEffects(state);
            var input = new Input { State = state, Ledger = ledger, Settings = state.HasPersistentData ? content.GetAll<CharacterAcquiredTraitSettingsSO>().Where(s => s != null).Single() : null,
                Modules = content.GetAll<CharacterAcquiredTraitModuleSO>().ToArray() };
            string owner = JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState() });
            for (int mode = 0; mode < 3; mode++)
            { Require(View(Validate(false, mode, input, input.Modules)) == View(Validate(true, mode, input, input.Modules)), "Actual pending validation differed."); comparisons++; }
            Require(owner == JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState() }), "Actual validation changed owner state.");
            pending += state.pendingRequests.Count(r => r != null && r.publicContextVersion == 1);
        }
        result["status"] = "PASS_PENDING_CONTEXT_READ_ACTUAL"; result["actual_comparisons"] = comparisons;
        result["actual_v1_pending_requests"] = pending; result["actual_owners_unchanged"] = true;
        return result;
    }

    internal static Action CreateRawProbe()
    {
        var inputs = Inputs(); bool reverse = false;
        return () => {
            using (Setup.Auto()) foreach (var input in inputs) { Consume(false, input); Consume(true, input); }
            foreach (var input in inputs)
            {
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool current)
                {
                    using (Markers[(input.Active ? 2 : 0) + (current ? 1 : 0)].Auto())
                        for (int i = 0; i < 5; i++) Consume(current, input);
                }
            }
            reverse = !reverse;
        };
    }

    private sealed class Input
    {
        internal CharacterAcquiredTraitAggregateState State;
        internal CharacterNarrativeLedger Ledger;
        internal CharacterAcquiredTraitSettingsSO Settings;
        internal CharacterAcquiredTraitModuleSO[] Modules;
        internal bool Active;
        internal Input Copy() => new() { State = State.Clone(), Ledger = Ledger?.Clone(), Settings = Settings, Modules = Modules, Active = Active };
    }
    private static Input[] Inputs()
    {
        var modules = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitModuleSO>();
        var settings = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitSettingsSO>();
        var inputs = new List<Input>();
        foreach (JToken actor in AcquiredTraitEffectValidationDebugScenarios.SavedActors())
        {
            var state = actor["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>();
            if (state.pendingRequests.Count != 1 || state.pendingRequests[0].publicContextVersion != 1) continue;
            bool active = state.CaptureActiveInstances().Any(); if (inputs.Any(i => i.Active == active)) continue;
            var ledger = actor["narrative"].ToObject<CharacterNarrativeLedger>();
            var authority = settings.Single(s => AcquiredPendingContextB57Reference.ValidateForEffectProjection(state, ledger, s, modules, out _).Count == 0);
            inputs.Add(new Input { State = state, Ledger = ledger, Settings = authority, Modules = modules, Active = active });
            if (inputs.Count == 2) break;
        }
        Require(inputs.Count == 2 && inputs.Any(i => i.Active) && inputs.Any(i => !i.Active), "Original stored active/pending V1 inputs missing.");
        return inputs.ToArray();
    }
    private static IReadOnlyList<CharacterAcquiredTraitValidationIssue> Validate(bool current, int mode, Input input, IEnumerable<CharacterAcquiredTraitModuleSO> modules)
    {
        if (mode == 0) return current ? CharacterAcquiredTraitStateValidator.ValidatePersistentState(input.State, input.Ledger)
            : AcquiredPendingContextB57Reference.ValidatePersistentState(input.State, input.Ledger);
        if (mode == 1) return current ? CharacterAcquiredTraitStateValidator.ValidateWithDefinitions(input.State, input.Ledger, input.Settings, modules)
            : AcquiredPendingContextB57Reference.ValidateWithDefinitions(input.State, input.Ledger, input.Settings, modules);
        return current ? CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(input.State, input.Ledger, input.Settings, modules, out _)
            : AcquiredPendingContextB57Reference.ValidateForEffectProjection(input.State, input.Ledger, input.Settings, modules, out _);
    }
    private static void Consume(bool current, Input input)
    {
        var issues = Validate(current, 2, input, input.Modules);
        Require(issues.Count == 0, "Measured original valid input became invalid."); consumed += issues.Count + input.State.pendingRequests.Count;
    }
    private static JArray Cpu(Input[] inputs)
    {
        var result = new JArray();
        foreach (var input in inputs)
        {
            for (int warm = 0; warm < 8; warm++) { Consume(false, input); Consume(true, input); }
            for (int pair = 0; pair < 8; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); var watch = Stopwatch.StartNew();
                for (int i = 0; i < 16; i++) Consume(current, input); watch.Stop();
                result.Add(new JObject { ["fixture"] = input.Active ? "Active" : "Pending", ["pair"] = pair, ["variant"] = current ? "reuse" : "b57", ["calls"] = 16, ["ms"] = watch.Elapsed.TotalMilliseconds, ["gen0"] = GC.CollectionCount(0) - gc });
            }
        }
        return result;
    }
    private static JArray TailCpu(Input[] inputs)
    {
        var result = new JArray();
        foreach (var input in inputs)
        {
            string state = JsonConvert.SerializeObject(input.State), ledger = JsonConvert.SerializeObject(input.Ledger);
            for (int warm = 0; warm < 64; warm++) { Consume(false, input); Consume(true, input); }
            for (int pair = 0; pair < 512; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0);
                long start = Stopwatch.GetTimestamp(); Consume(current, input); long elapsed = Stopwatch.GetTimestamp() - start;
                int collections = GC.CollectionCount(0) - gc;
                result.Add(new JObject { ["fixture"] = input.Active ? "Active" : "Pending", ["pair"] = pair,
                    ["variant"] = current ? "reuse" : "b57", ["calls"] = 1, ["ms"] = elapsed * 1000.0 / Stopwatch.Frequency, ["gen0"] = collections });
            }
            Require(state == JsonConvert.SerializeObject(input.State) && ledger == JsonConvert.SerializeObject(input.Ledger), "Tail measurement changed its input owner.");
        }
        return result;
    }
    private static IEnumerable<(string Name, Action<CharacterAcquiredTraitPendingRequestState> Change)> Mutations(NarrativePublicContextMaterialSnapshot sample)
    {
        foreach (var field in typeof(NarrativePublicContextMaterialSnapshot).GetFields(BindingFlags.Instance | BindingFlags.Public))
            yield return ("context." + field.Name, r => Change(field, r.publicContext));
        foreach (string listName in new[] { "entities", "publicFacts", "events", "motifs" })
        {
            var field = typeof(NarrativePublicContextMaterialSnapshot).GetField(listName); var list = (IList)field.GetValue(sample);
            Require(list.Count >= 2 && list[0] != null, "Stored context lacks row/reorder coverage: " + listName);
            foreach (var member in list[0].GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                yield return (listName + "." + member.Name, r => Change(member, ((IList)field.GetValue(r.publicContext))[0]));
            yield return (listName + ".append-null", r => ((IList)field.GetValue(r.publicContext)).Add(null));
            yield return (listName + ".reorder", r => { var rows = (IList)field.GetValue(r.publicContext); var row = rows[0]; rows[0] = rows[1]; rows[1] = row; });
        }
        yield return ("request.target", r => r.targetPersistentId += "changed");
        yield return ("request.evidence", r => r.evidenceFactIds[0] += "changed");
        yield return ("request.version", r => r.publicContextVersion++);
        static void Change(FieldInfo field, object target)
        {
            object value = field.GetValue(target);
            if (field.FieldType == typeof(string)) field.SetValue(target, (string)value + "changed");
            else if (field.FieldType == typeof(int)) field.SetValue(target, (int)value + 1);
            else if (field.FieldType == typeof(bool)) field.SetValue(target, !(bool)value);
            else if (field.FieldType.IsEnum) field.SetValue(target, Enum.ToObject(field.FieldType, Convert.ToInt32(value) + 1));
            else if (typeof(IList).IsAssignableFrom(field.FieldType)) field.SetValue(target, null);
            else throw new InvalidOperationException("Uncovered raw context field: " + field.Name);
        }
    }
    private static void Inventory<T>(string fields)
    { Require(typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name).OrderBy(n => n).SequenceEqual(fields.Split(' ').OrderBy(n => n)), "Raw context DTO inventory changed: " + typeof(T).Name); }
    private sealed class CallbackList<T> : List<T>, IReadOnlyList<T>
    {
        internal CallbackList(IEnumerable<T> values) : base(values) { }
        int IReadOnlyCollection<T>.Count => throw new InvalidOperationException("qa:proof-called-custom-count");
        T IReadOnlyList<T>.this[int index] => throw new InvalidOperationException("qa:proof-called-custom-indexer");
    }
    private static string View(IReadOnlyList<CharacterAcquiredTraitValidationIssue> issues) => JsonConvert.SerializeObject(issues.Select(i => new { code = (int)i.Code, i.Message }));
    private static string Capture(Func<string> action) { try { return "value:" + action(); } catch (Exception e) { return "error:" + e.GetType().FullName + "|" + e.Message; } }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
