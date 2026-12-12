#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class DefinitionValidationReuseVerifier
{
    internal const string ActiveBeforeName = "Audit.DefinitionProjection.Active.Before", ActiveAfterName = "Audit.DefinitionProjection.Active.After";
    internal const string PendingBeforeName = "Audit.DefinitionProjection.Pending.Before", PendingAfterName = "Audit.DefinitionProjection.Pending.After";
    internal const string OriginalName = "Audit.DefinitionValidation.Original", ColdName = "Audit.DefinitionValidation.Cold";
    internal const string HitName = "Audit.DefinitionValidation.Hit", ChangeName = "Audit.DefinitionValidation.Change";
    private static readonly ProfilerMarker ActiveBefore = new(ActiveBeforeName), ActiveAfter = new(ActiveAfterName);
    private static readonly ProfilerMarker PendingBefore = new(PendingBeforeName), PendingAfter = new(PendingAfterName);
    private static readonly ProfilerMarker Original = new(OriginalName), Cold = new(ColdName), Hit = new(HitName), Change = new(ChangeName);
    private static readonly ProfilerMarker Setup = new("Audit.DefinitionValidation.Setup");
    private const string Id = "capability:qa:validation";
    private static readonly FieldInfo Slot = typeof(CharacterSkillCapabilityFormulaDefinition).GetField("validationSnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo[] FormulaFields = typeof(CharacterSkillCapabilityFormulaDefinition).GetFields(BindingFlags.Public | BindingFlags.Instance);
    private static long consumed;

    internal static JObject VerifyControlled()
    {
        Inventory(typeof(CharacterSkillCapabilityFormulaDefinition), "appliedParameterIds baseCost triggerFrequencyCostPerUnit guaranteedProcCost areaCostPerExtraTarget multiEffectCostPerExtraEffect pairSynergyCosts narrativeAffinity affinityKeys conflictGroups forbiddenSynergies formatterId applicatorId parameterRanges");
        Inventory(typeof(CharacterSkillFormulaAxisDefinition), "parameterId minimumUnits maximumUnits quantumUnits decimalPlaces costPerQuantum");
        Inventory(typeof(CharacterSkillPairSynergyCostDefinition), "otherCapabilityId cost");
        Require(Slot != null && Slot.IsNotSerialized && !Slot.IsStatic, "Validation proof must be one nonserialized instance slot.");
        int comparisons = 0, failures = 0; var labels = new JArray();
        foreach (var test in Mutations())
        {
            var formula = Prototype(); var original = Clone(formula);
            var held = formula.ToRuntimeForValidation(Id); string heldValue = View(held); object previous = Slot.GetValue(formula);
            Require(ReferenceEquals(held, formula.ToRuntimeForValidation(Id)), "Unchanged input did not reuse its private proof.");
            test.Change(formula);
            string expected = Capture(() => View(formula.ToRuntime(Id)));
            string actual = Capture(() => View(formula.ToRuntimeForValidation(Id)));
            Require(actual == expected, "Raw input mutation changed descriptor/error: " + test.Name + " / " + expected + " / " + actual);
            if (expected.StartsWith("error:", StringComparison.Ordinal))
            { Require(ReferenceEquals(previous, Slot.GetValue(formula)), "Failed constructor published a partial proof: " + test.Name); failures++; }
            Require(View(held) == heldValue, "Mutable input changed a previously returned descriptor: " + test.Name);
            Restore(formula, original);
            Require(View(formula.ToRuntimeForValidation(Id)) == View(formula.ToRuntime(Id)), "Restored input did not immediately recover: " + test.Name);
            comparisons++; labels.Add(test.Name);
        }
        foreach (string key in new[] { (string)null, "", " ", "capability:qa:other", Id })
        {
            var formula = Prototype(); formula.ToRuntimeForValidation(Id); object previous = Slot.GetValue(formula);
            string expected = Capture(() => View(formula.ToRuntime(key)));
            Require(expected == Capture(() => View(formula.ToRuntimeForValidation(key))), "Capability argument changed result/error.");
            if (key != Id) Require(ReferenceEquals(previous, Slot.GetValue(formula)), "Failed or non-self mirror input replaced a valid proof.");
            comparisons++;
        }
        var equivalent = Prototype(); var first = equivalent.ToRuntimeForValidation(Id);
        Restore(equivalent, Clone(equivalent));
        Require(ReferenceEquals(first, equivalent.ToRuntimeForValidation(Id)), "Equal replacement lists/items missed exact value reuse.");
        var publicA = equivalent.ToRuntime(Id); var publicB = equivalent.ToRuntime(Id);
        Require(!ReferenceEquals(publicA, publicB) && !ReferenceEquals(first, publicA) && View(publicA) == View(first), "Public constructor stopped returning isolated fresh objects.");
        RejectMutation(() => ((IList<string>)publicA.AffinityKeys).Add("qa:write"));
        RejectMutation(() => ((IDictionary<string, NarrativeFormulaQuantizedRange>)publicA.Ranges).Clear());
        string json = JsonConvert.SerializeObject(equivalent), unityJson = JsonUtility.ToJson(equivalent);
        equivalent.ToRuntimeForValidation(Id);
        Require(json == JsonConvert.SerializeObject(equivalent) && unityJson == JsonUtility.ToJson(equivalent)
            && Slot.GetValue(Clone(equivalent)) == null, "Private proof leaked into serialization or clone.");

        int budgets = VerifyBudgets();
        var authored = VerifyAuthored();
        long[] retained = new long[3];
        // Prime JIT/generic/marker work before the controlled retained delta.
        var prime = Prototype(); prime.ToRuntimeForValidation(Id);
        for (int sample = 0; sample < retained.Length; sample++) retained[sample] = RetainedDelta(64);
        GC.KeepAlive(prime);
        var retainedCanary = CreateRetentionCanary();
        Require(retainedCanary.Length == 64 && retainedCanary.All(value => Slot.GetValue(value) != null), "Retained object canary lost its64completed cache roots.");
        GC.KeepAlive(retainedCanary);
        return new JObject { ["status"] = "PASS_DEFINITION_VALIDATION_REUSE_CONTROLLED", ["raw_comparisons"] = comparisons,
            ["matched_constructor_failures"] = failures, ["mutation_cases"] = labels, ["input_inventory"] = "formula14/axis6/synergy2 plus capability argument",
            ["public_fresh_and_readonly_isolation"] = true, ["nonserialized"] = true, ["failed_constructor_slot_unchanged"] = true,
            ["cache_budget_cases"] = budgets, ["maximum_slots_per_formula"] = 1, ["maximum_entries"] = CharacterSkillFormulaValidationSnapshot.MaximumEntries,
            ["maximum_characters"] = CharacterSkillFormulaValidationSnapshot.MaximumCharacters, ["authored_definition_checks"] = authored,
            ["retained_controlled_groups"] = 3, ["formulas_per_retained_group"] = 64,
            ["retained_managed_delta_bytes"] = new JArray(retained),
            ["retained_global_delta_is_diagnostic_only"] = true, ["official_retained_object_snapshot_required"] = true,
            ["retained_scope"] = "Process-wide forced-GC differences include unrelated Editor memory and are diagnostics. Completion requires the separate official64cache canary object graph; one slot and entry/character budgets are checked here." };
    }

    internal static CharacterSkillCapabilityFormulaDefinition[] CreateRetentionCanary()
    {
        var values=Enumerable.Range(0,64).Select(_=>Prototype()).ToArray();
        foreach(var value in values)value.ToRuntimeForValidation(Id);
        Require(values.All(value=>Slot.GetValue(value)!=null),"Definition retention canary is incomplete.");
        return values;
    }

    private static int VerifyBudgets()
    {
        int cases = 0;
        foreach (int target in new[] { CharacterSkillFormulaValidationSnapshot.MaximumEntries, CharacterSkillFormulaValidationSnapshot.MaximumEntries + 1 })
        {
            var value = Prototype(); value.ToRuntimeForValidation(Id);
            int other = value.parameterRanges.Count + value.pairSynergyCosts.Count + value.appliedParameterIds.Count + value.affinityKeys.Count + value.conflictGroups.Count;
            value.forbiddenSynergies = Enumerable.Range(0, target-other).Select(i => "capability:forbid:" + i).ToList();
            Require(View(value.ToRuntimeForValidation(Id)) == View(value.ToRuntime(Id)), "Entry budget changed valid input.");
            Require((Slot.GetValue(value) != null) == (target == CharacterSkillFormulaValidationSnapshot.MaximumEntries), "Entry retention budget failed."); cases++;
        }
        foreach (int target in new[] { CharacterSkillFormulaValidationSnapshot.MaximumCharacters, CharacterSkillFormulaValidationSnapshot.MaximumCharacters + 1 })
        {
            var value = Prototype(); value.ToRuntimeForValidation(Id);
            int current = Characters(value, Id); value.affinityKeys[0] = new string('x', value.affinityKeys[0].Length + target-current);
            Require(View(value.ToRuntimeForValidation(Id)) == View(value.ToRuntime(Id)), "Character budget changed valid input.");
            Require((Slot.GetValue(value) != null) == (target == CharacterSkillFormulaValidationSnapshot.MaximumCharacters), "Character retention budget failed."); cases++;
        }
        var formula = Prototype(); ReplaceProof(formula);
        Require(Slot.GetValue(formula) != null, "Replacement lost its completed proof."); GC.KeepAlive(formula); cases++;
        return cases;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReplaceProof(CharacterSkillCapabilityFormulaDefinition formula)
    {
        formula.ToRuntimeForValidation(Id);
        for (int i=0;i<32;i++)
        {
            object old=Slot.GetValue(formula);string key=Id+":"+i;formula.formatterId=key;formula.applicatorId=key;
            formula.ToRuntimeForValidation(key);object current=Slot.GetValue(formula);
            Require(!ReferenceEquals(old,current) && current!=null,"Capability replacement did not replace its one slot.");
            Require(current.GetType().GetFields(BindingFlags.Instance|BindingFlags.NonPublic).All(field=>!ReferenceEquals(field.GetValue(current),old)),"A new proof retained its predecessor.");
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long RetainedDelta(int count)
    {
        var values = Enumerable.Range(0, count).Select(_ => Prototype()).ToArray();
        foreach (var value in values) _ = value.ToRuntime(Id);
        Collect(); long before = GC.GetTotalMemory(true);
        foreach (var value in values) _ = value.ToRuntimeForValidation(Id);
        Collect(); long after = GC.GetTotalMemory(true);
        Require(values.All(value => Slot.GetValue(value) != null), "Retained group did not populate one slot per formula.");
        GC.KeepAlive(values); return after-before;
    }
    private static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

    private static JArray VerifyAuthored()
    {
        var results = new JArray();
        foreach (var source in AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitSettingsSO>())
        {
            string before = JsonUtility.ToJson(source);
            Require(Issues(DefinitionValidationB43Reference.ValidateSettings(source)) == Issues(source.ValidateDefinition()), "Authored settings issue order changed.");
            foreach (var drawback in source.DrawbackCapabilities)
            {
                string expected = Issues(DefinitionValidationB43Reference.ValidateDrawback(drawback));
                Require(expected == Issues(drawback.ValidateDefinition()), "Authored drawback issue order changed.");
                var detached = JsonUtility.FromJson<CharacterAcquiredTraitDrawbackCapabilityDefinition>(JsonUtility.ToJson(drawback));
                _ = detached.ValidateDefinition(); detached.formula.baseCost = -1;
                Require(Issues(DefinitionValidationB43Reference.ValidateDrawback(detached)) == Issues(detached.ValidateDefinition()), "Warm drawback formula corruption was hidden.");
                detached.formula.baseCost = 1; detached.capabilityId = " ";
                Require(Issues(DefinitionValidationB43Reference.ValidateDrawback(detached)) == Issues(detached.ValidateDefinition()), "Drawback multi-error ordering changed.");
            }
            Require(before == JsonUtility.ToJson(source), "Settings authoring serialization changed after validation.");
            results.Add(new JObject { ["kind"] = "settings", ["id"] = source.SettingsId, ["drawbacks"] = source.DrawbackCapabilities.Count });
        }
        foreach (var source in AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitModuleSO>())
        {
            string before = JsonUtility.ToJson(source);
            Require(Issues(DefinitionValidationB43Reference.ValidateModule(source)) == Issues(source.ValidateDefinition()), "Authored module issue order changed.");
            var detached = ScriptableObject.CreateInstance<CharacterAcquiredTraitModuleSO>();
            try
            {
                JsonUtility.FromJsonOverwrite(before, detached); _ = detached.ValidateDefinition();
                detached.Formula.parameterRanges[0].quantumUnits = 0;
                Require(Issues(DefinitionValidationB43Reference.ValidateModule(detached)) == Issues(detached.ValidateDefinition()), "Warm module range corruption was hidden.");
                Set(detached, "moduleId", " "); Set(detached, "capabilityId", " ");
                Require(Issues(DefinitionValidationB43Reference.ValidateModule(detached)) == Issues(detached.ValidateDefinition()), "Module multi-error ordering changed.");
            }
            finally { UnityEngine.Object.DestroyImmediate(detached); }
            Require(before == JsonUtility.ToJson(source), "Module authoring serialization changed after validation.");
            var a = source.RequireFormulaDescriptor(); var b = source.RequireFormulaDescriptor();
            Require(!ReferenceEquals(a, b) && View(a) == View(b), "Public module descriptor lost fresh isolation.");
            results.Add(new JObject { ["kind"] = "module", ["id"] = source.ModuleId });
        }
        return results;
    }

    internal static JObject VerifyActual()
    {
        var inputs = SavedInputs(); var checks = new JArray();
        foreach (var input in inputs)
        {
            string state = JsonConvert.SerializeObject(input.State), ledger = JsonConvert.SerializeObject(input.Ledger);
            string expected = Sources(DefinitionValidationB43Reference.Project(input.State, input.Ledger, input.Settings, input.Modules));
            Require(expected == Sources(CharacterAcquiredTraitEffectSourceProjection.Project(input.State, input.Ledger, input.Settings, input.Modules)), "Stored complete source output changed.");
            Require(state == JsonConvert.SerializeObject(input.State) && ledger == JsonConvert.SerializeObject(input.Ledger), "Projection changed the stored state/ledger owner.");
            checks.Add(new JObject { ["fixture"] = input.Active ? "active" : "pending", ["source_output_equal"] = true, ["owner_unchanged"] = true });
        }
        var cpu = new JArray();
        foreach (var input in inputs)
        {
            Action before = () => Consume(DefinitionValidationB43Reference.Project(input.State, input.Ledger, input.Settings, input.Modules));
            Action after = () => Consume(CharacterAcquiredTraitEffectSourceProjection.Project(input.State, input.Ledger, input.Settings, input.Modules));
            for (int warm = 0; warm < 8; warm++) { before(); after(); }
            for (int pair = 0; pair < 8; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool reuse = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < 8; i++) if (reuse) after(); else before();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                cpu.Add(new JObject { ["fixture"] = input.Active ? "active" : "pending", ["pair"] = pair, ["variant"] = reuse ? "reuse" : "b43-full",
                    ["calls"] = 8, ["ms"] = ms, ["gen0"] = GC.CollectionCount(0)-gc });
            }
        }
        return new JObject { ["status"] = "PASS_DEFINITION_VALIDATION_REUSE_ACTUAL", ["stored_inputs"] = checks,
            ["cpu"] = cpu, ["core_cpu"] = MeasureCoreCpu(), ["allocationMeasured"] = false,
            ["reference_scope"] = "Frozen B43 complete state validator/source projection and definition bodies. Typed private-string getters and weak wrapper lookup are on the reference path; binding and warmup occur outside measured scopes. Same original saved state/ledger/authored definitions, no world writes." };
    }

    internal static Action CreateRawProbe()
    {
        var inputs = SavedInputs(); bool reverse = false;var stable=Prototype();stable.ToRuntimeForValidation(Id);
        foreach (var input in inputs) for (int warm = 0; warm < 8; warm++)
        { Consume(DefinitionValidationB43Reference.Project(input.State,input.Ledger,input.Settings,input.Modules)); Consume(CharacterAcquiredTraitEffectSourceProjection.Project(input.State,input.Ledger,input.Settings,input.Modules)); }
        return () => {
            CharacterSkillCapabilityFormulaDefinition[] originals,cold,changed;
            using(Setup.Auto())
            { originals=Prepare(5,false);cold=Prepare(5,false);changed=Prepare(5,true); }
            foreach (var input in inputs) for (int i = 0; i < 5; i++)
                if (reverse) { Run(input,true); Run(input,false); } else { Run(input,false); Run(input,true); }
            for(int turn=0;turn<4;turn++)
            {
                int variant=reverse?3-turn:turn;
                ProfilerMarker marker=variant==0?Original:variant==1?Cold:variant==2?Hit:Change;
                using(marker.Auto())for(int i=0;i<5;i++)ConsumeDescriptor(variant==0?originals[i].ToRuntime(Id):variant==1?cold[i].ToRuntimeForValidation(Id):variant==2?stable.ToRuntimeForValidation(Id):changed[i].ToRuntimeForValidation(Id));
            }
            reverse = !reverse;
        };
        void Run(Input input, bool reuse)
        {
            ProfilerMarker marker = input.Active ? reuse ? ActiveAfter : ActiveBefore : reuse ? PendingAfter : PendingBefore;
            using (marker.Auto()) Consume(reuse ? CharacterAcquiredTraitEffectSourceProjection.Project(input.State,input.Ledger,input.Settings,input.Modules)
                : DefinitionValidationB43Reference.Project(input.State,input.Ledger,input.Settings,input.Modules));
        }
    }
    private static CharacterSkillCapabilityFormulaDefinition[] Prepare(int count,bool change)
    {
        var values=Enumerable.Range(0,count).Select(_=>Prototype()).ToArray();
        if(change)foreach(var value in values){value.ToRuntimeForValidation(Id);value.baseCost++;}
        return values;
    }
    private static JArray MeasureCoreCpu()
    {
        var rows=new JArray();var stable=Prototype();stable.ToRuntimeForValidation(Id);
        for(int round=0;round<8;round++)for(int turn=0;turn<4;turn++)
        {
            int variant=(round+turn)%4;var values=Prepare(16,variant==3);
            int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<16;i++)ConsumeDescriptor(variant==0?values[i].ToRuntime(Id):variant==2?stable.ToRuntimeForValidation(Id):values[i].ToRuntimeForValidation(Id));
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            rows.Add(new JObject{["round"]=round,["variant"]=new[]{"original","cold","hit","change"}[variant],["calls"]=16,["ms"]=ms,["gen0"]=GC.CollectionCount(0)-gc});
        }
        return rows;
    }
    private static void ConsumeDescriptor(NarrativeFormulaCapabilityDescriptor value)=>consumed=unchecked(consumed+value.BaseCost+value.AppliedParameterIds.Count);
    private sealed class Input
    { internal CharacterAcquiredTraitAggregateState State; internal CharacterNarrativeLedger Ledger; internal CharacterAcquiredTraitSettingsSO Settings; internal CharacterAcquiredTraitModuleSO[] Modules; internal bool Active; }
    private static List<Input> SavedInputs()
    {
        var modules = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitModuleSO>();
        var settings = AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterAcquiredTraitSettingsSO>();
        var result = new List<Input>(); bool active = false, pending = false;
        foreach (JToken actor in AcquiredTraitEffectValidationDebugScenarios.SavedActors())
        {
            if (active && pending) break;
            var state = actor["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>();
            if (!state.HasPersistentData) continue;
            bool hasActive = state.CaptureActiveInstances().Any(); bool useActive = !active && hasActive;
            bool usePending = !pending && !hasActive && state.pendingRequests.Count>0;
            if (!useActive && !usePending) continue;
            var ledger = actor["narrative"].ToObject<CharacterNarrativeLedger>();
            var authority = settings.Single(value => Capture(() => Sources(DefinitionValidationB43Reference.Project(state,ledger,value,modules))).StartsWith("value:",StringComparison.Ordinal));
            Require(state.pendingRequests.Any(value => value.publicContextVersion==1), "Original source input lost full V1 public context.");
            result.Add(new Input { State=state,Ledger=ledger,Settings=authority,Modules=modules,Active=useActive }); active|=useActive;pending|=usePending;
        }
        Require(active && pending && result.Count==2,"Original source inputs missing active/pending distinction.");return result;
    }

    private static IEnumerable<(string Name, Action<CharacterSkillCapabilityFormulaDefinition> Change)> Mutations()
    {
        foreach (string field in new[] { "baseCost", "triggerFrequencyCostPerUnit", "guaranteedProcCost", "areaCostPerExtraTarget", "multiEffectCostPerExtraEffect" })
            foreach (int value in new[] { -1, 0, int.MaxValue })
            { string key=field;int number=value;yield return (key+"="+number, formula=>typeof(CharacterSkillCapabilityFormulaDefinition).GetField(key).SetValue(formula,number)); }
        foreach (float value in new[] { -1f, -0f, 0f, float.Epsilon, float.MaxValue, float.NaN, float.PositiveInfinity })
        { float number=value;yield return ("narrativeAffinity:"+BitConverter.SingleToInt32Bits(number),formula=>formula.narrativeAffinity=number); }
        foreach (string field in new[] { "formatterId", "applicatorId" })
            foreach (string value in new[] { (string)null,""," ","other:mirror" })
            { string key=field,text=value;yield return (key+":"+(text??"<null>"),formula=>typeof(CharacterSkillCapabilityFormulaDefinition).GetField(key).SetValue(formula,text)); }
        foreach (string field in new[] { "appliedParameterIds", "affinityKeys", "conflictGroups", "forbiddenSynergies" })
        {
            string key=field;
            foreach (string kind in new[] { "null", "empty", "null-item", "whitespace", "duplicate", "reverse", "replace-value", "equal-copy" })
            {
                string change=kind;
                yield return (key+":"+change,formula=>{
                    FieldInfo info=typeof(CharacterSkillCapabilityFormulaDefinition).GetField(key);var list=(List<string>)info.GetValue(formula);
                    switch(change) {
                        case "null":info.SetValue(formula,null);break;case "empty":list.Clear();break;case "null-item":list[0]=null;break;
                        case "whitespace":list[0]=" ";break;case "duplicate":list.Add(list[0]);break;case "reverse":list.Reverse();break;
                        case "replace-value":list[0]="value:replacement";break;case "equal-copy":info.SetValue(formula,list.ToList());break;
                    }
                });
            }
        }
        foreach (string kind in new[] { "null", "empty", "null-item", "reverse", "duplicate", "equal-copy" })
        { string change=kind;yield return ("ranges:"+change,formula=>{switch(change) {
            case "null":formula.parameterRanges=null;break;case "empty":formula.parameterRanges.Clear();break;case "null-item":formula.parameterRanges[0]=null;break;
            case "reverse":formula.parameterRanges.Reverse();break;case "duplicate":formula.parameterRanges.Add(formula.parameterRanges[0]);break;
            case "equal-copy":formula.parameterRanges=Clone(formula).parameterRanges;break;
        }}); }
        foreach (string value in new[] { (string)null,""," ",NarrativeFormulaParameterIds.Duration })
        { string text=value;yield return ("axis.parameterId:"+(text??"null"),formula=>formula.parameterRanges[0].parameterId=text); }
        foreach (string field in new[] { "minimumUnits", "maximumUnits", "quantumUnits" })
            foreach (long value in new[] { -1L,0L,2L,long.MaxValue })
            { string key=field;long number=value;yield return ("axis."+key+"="+number,formula=>typeof(CharacterSkillFormulaAxisDefinition).GetField(key).SetValue(formula.parameterRanges[0],number)); }
        foreach (string field in new[] { "decimalPlaces", "costPerQuantum" })
            foreach (int value in new[] { -1,0,6,7,int.MaxValue })
            { string key=field;int number=value;yield return ("axis."+key+"="+number,formula=>typeof(CharacterSkillFormulaAxisDefinition).GetField(key).SetValue(formula.parameterRanges[0],number)); }
        foreach (string kind in new[] { "null", "empty", "null-item", "duplicate", "equal-copy" })
        { string change=kind;yield return ("synergy:"+change,formula=>{switch(change) {
            case "null":formula.pairSynergyCosts=null;break;case "empty":formula.pairSynergyCosts.Clear();break;case "null-item":formula.pairSynergyCosts[0]=null;break;
            case "duplicate":formula.pairSynergyCosts.Add(formula.pairSynergyCosts[0]);break;case "equal-copy":formula.pairSynergyCosts=Clone(formula).pairSynergyCosts;break;
        }}); }
        foreach (string value in new[] { (string)null,""," ",Id,"capability:different" })
        { string text=value;yield return ("synergy.otherCapabilityId:"+(text??"null"),formula=>formula.pairSynergyCosts[0].otherCapabilityId=text); }
        foreach (int value in new[] { -1,0,int.MaxValue })
        { int number=value;yield return ("synergy.cost="+number,formula=>formula.pairSynergyCosts[0].cost=number); }
        yield return ("multiple-errors",formula=>{formula.parameterRanges=null;formula.baseCost=-1;formula.affinityKeys=null;formula.formatterId=null;});
        yield return ("unapplied-variable-axis",formula=>formula.parameterRanges[2].maximumUnits=1);
    }
    private static CharacterSkillCapabilityFormulaDefinition Prototype() => new()
    {
        appliedParameterIds=new List<string>{NarrativeFormulaParameterIds.Magnitude,NarrativeFormulaParameterIds.Duration},baseCost=1,
        triggerFrequencyCostPerUnit=1,guaranteedProcCost=1,areaCostPerExtraTarget=1,multiEffectCostPerExtraEffect=1,narrativeAffinity=1f,
        affinityKeys=new List<string>{"affinity:a","affinity:b"},conflictGroups=new List<string>{"conflict:a","conflict:b"},
        forbiddenSynergies=new List<string>{"capability:forbid:a","capability:forbid:b"},formatterId=Id,applicatorId=Id,
        pairSynergyCosts=new List<CharacterSkillPairSynergyCostDefinition>{new(){otherCapabilityId="capability:synergy",cost=1}},
        parameterRanges=NarrativeFormulaParameterIds.Required.Select((id,index)=>new CharacterSkillFormulaAxisDefinition{parameterId=id,minimumUnits=0,maximumUnits=index==0?10:0,quantumUnits=1,decimalPlaces=0,costPerQuantum=1}).ToList()
    };
    private static CharacterSkillCapabilityFormulaDefinition Clone(CharacterSkillCapabilityFormulaDefinition value) => JsonConvert.DeserializeObject<CharacterSkillCapabilityFormulaDefinition>(JsonConvert.SerializeObject(value));
    private static void Restore(CharacterSkillCapabilityFormulaDefinition target,CharacterSkillCapabilityFormulaDefinition source)
    { foreach(var field in FormulaFields)field.SetValue(target,field.GetValue(source)); }
    private static int Characters(CharacterSkillCapabilityFormulaDefinition value,string key) => key.Length+value.formatterId.Length+value.applicatorId.Length
        +value.appliedParameterIds.Concat(value.affinityKeys).Concat(value.conflictGroups).Concat(value.forbiddenSynergies).Sum(x=>x.Length)
        +value.parameterRanges.Sum(x=>x.parameterId.Length)+value.pairSynergyCosts.Sum(x=>x.otherCapabilityId.Length);
    private static void Inventory(Type type,string names) => Require(type.GetFields(BindingFlags.Public|BindingFlags.Instance).Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal)
        .SequenceEqual(names.Split(' ').OrderBy(x=>x,StringComparer.Ordinal)),"Raw validation input schema changed: "+type.Name);
    private static string View(NarrativeFormulaCapabilityDescriptor value) => JsonConvert.SerializeObject(new {
        value.CapabilityId, ranges=value.Ranges.Select(pair=>new { pair.Key, pair.Value.ParameterId,
            pair.Value.MinimumUnits,pair.Value.MaximumUnits,pair.Value.QuantumUnits,pair.Value.DecimalPlaces,pair.Value.CostPerQuantum,
            stepCount=Capture(()=>pair.Value.StepCount) }),value.AppliedParameterIds,value.BaseCost,value.TriggerFrequencyCostPerUnit,
        value.GuaranteedProcCost,value.AreaCostPerExtraTarget,value.MultiEffectCostPerExtraEffect,value.PairSynergyCosts,value.NarrativeAffinity,
        value.AffinityKeys,value.ConflictGroups,value.ForbiddenSynergies,value.FormatterId,value.ApplicatorId
    })+"|affinity-bits:"+BitConverter.DoubleToInt64Bits(value.NarrativeAffinity);
    private static string Issues(IReadOnlyList<string> values) => JsonConvert.SerializeObject(values);
    private static string Sources(IReadOnlyList<IGameplayEffectSource> values) => JsonConvert.SerializeObject(values.Select(x=>new { x.SourceRef.Kind,x.SourceRef.SourceId,
        bindings=x.Effects.Select(b=>new { b.bindingId,definition=b.definition?.EffectId,condition=b.condition?.ConditionId,bits=BitConverter.SingleToInt32Bits(b.value) }) }));
    private static string Capture(Func<object> read) {try{return "value:"+read();}catch(Exception error){return "error:"+error.GetType().FullName+"|"+(error as ArgumentException)?.ParamName+"|"+error.Message;}}
    private static void Consume(IReadOnlyList<IGameplayEffectSource> values) { consumed+=values.Count;foreach(var source in values)foreach(var binding in source.Effects)consumed=unchecked(consumed+BitConverter.SingleToInt32Bits(binding.value)); }
    private static void Set(object value,string field,object data) => value.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(value,data);
    private static void RejectMutation(Action change) {try{change();}catch(NotSupportedException){return;}throw new InvalidOperationException("Public descriptor collection allowed mutation.");}
    private static void Require(bool value,string message) {if(!value)throw new InvalidOperationException(message);}
}
#endif
