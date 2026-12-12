#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class SkillPolicyDraftValidationVerifier
{
    internal const string ReuseBeforeName = "Audit.SkillPolicy.ReadAgain", ReuseAfterName = "Audit.SkillPolicy.ReuseRead";

    internal const string ValidatedPolicyAfterName = "Audit.DraftPolicy.DraftAfter";

    internal static Action CreateValidatedPolicyProbe(IReadOnlyList<CharacterActor> population,
        ICharacterSkillGenerationService generator, CharacterSkillSystemSettingsSO settings, out string report)
    {
        bool sharedEvidence = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_DRAFT_EVIDENCE") == "1";
        var buildEvidence = (Func<CharacterNarrativeLedger,
            IEnumerable<GameplayOutcomeEvidenceBindingSnapshot>, NarrativeFormulaStrengthPolicy,
            NarrativeFormulaEvidence[]>)typeof(CharacterSkillFormulaGeneration)
            .GetMethod("BuildEvidence", BindingFlags.NonPublic | BindingFlags.Static, null,
                new[] { typeof(CharacterNarrativeLedger), typeof(IEnumerable<GameplayOutcomeEvidenceBindingSnapshot>),
                    typeof(NarrativeFormulaStrengthPolicy) }, null)
            .CreateDelegate(typeof(Func<CharacterNarrativeLedger,
                IEnumerable<GameplayOutcomeEvidenceBindingSnapshot>, NarrativeFormulaStrengthPolicy,
                NarrativeFormulaEvidence[]>));
        NarrativeFormulaStrengthPolicy ReadBefore()
        {
            settings.ValidateFormulaCatalogForDraft();
            return settings.RequireFormulaPolicyForDraft();
        }
        NarrativeFormulaStrengthPolicy preparedPolicy = settings.ValidateFormulaCatalogForDraft();
        string policy = JsonConvert.SerializeObject(ReadBefore());
        Require(policy == JsonConvert.SerializeObject(settings.ValidateFormulaCatalogForDraft()),
            "Validated catalog returned a different runtime policy.");
        var samples = population.Where(actor => actor != null && actor.Progression != null && !actor.IsDead)
            .Take(2).SelectMany(actor => new[] { CharacterSkillKind.Active, CharacterSkillKind.Passive, CharacterSkillKind.Ultimate }
                .Select(kind => (Actor: actor, Kind: kind))).ToArray();
        Require(samples.Length == 6, "Draft policy probe requires two actual actors and three skill kinds.");
        CharacterSkillDraft Create((CharacterActor Actor, CharacterSkillKind Kind) sample, bool previous)
        {
            // Reconstruct the removed work for the selected comparison;
            // the rest of draft generation uses the production path.
            if (previous && !sharedEvidence) _ = settings.RequireFormulaPolicyForDraft();
            var draft = generator.CreateDraft(sample.Actor.Progression, sample.Kind,
                sample.Kind == CharacterSkillKind.Active ? 5 : sample.Kind == CharacterSkillKind.Passive ? 1 : 50);
            if (previous && sharedEvidence)
            {
                // Reconstruct only the removed standalone initialization preparation.
                var facts = sample.Actor.Progression.NarrativeLedger.Facts
                    .Where(value => value != null && value.milestoneCount > 0)
                    .OrderBy(CharacterSkillFormulaGeneration.BuildEvidenceId, StringComparer.Ordinal).ToArray();
                var evidence = buildEvidence(sample.Actor.Progression.NarrativeLedger,
                    draft.outcomeEvidenceBindings, preparedPolicy);
                _ = NarrativeFormulaCore.CalculateStrength(preparedPolicy, evidence);
                GC.KeepAlive(facts);
            }
            return draft;
        }
        foreach (var sample in samples)
            Require(JsonUtility.ToJson(Create(sample, true)) == JsonUtility.ToJson(Create(sample, false)),
                "Actual draft fields, random rules, offers or owner binding changed.");
        if (sharedEvidence)
        {
            foreach (var sample in samples)
            {
                var draft = Create(sample, false);
                var standalone = draft.Clone();
                CharacterSkillFormulaGeneration.InitializeModuleSelection(sample.Actor.Progression,
                    standalone, settings, draft.outcomeEvidenceBindings, preparedPolicy);
                Require(JsonUtility.ToJson(draft) == JsonUtility.ToJson(standalone),
                    "Shared narrative preparation changed draft rules, budget, offers, hashes or outcome bindings.");
            }
            var empty = new GameObject("DraftEvidenceEmptyLedger");
            try
            {
                bool rejected = false;
                try { CharacterSkillFormulaGeneration.PrepareNarrativeFormula(
                    empty.AddComponent<CharacterProgression>(), settings,
                    Array.Empty<GameplayOutcomeEvidenceBindingSnapshot>(), preparedPolicy); }
                catch (InvalidOperationException error)
                { rejected = error.Message == "New CharacterSkill formula generation requires at least one meaningful narrative evidence fact."; }
                Require(rejected, "Empty narrative evidence changed its failure.");
            }
            finally { UnityEngine.Object.DestroyImmediate(empty); }
        }
        var fixture = sharedEvidence ? null : EditorCharacterSkillSettingsFactory.CreateTransientDefaults();
        int failures = 0;
        try
        {
            if (fixture != null)
            {
                string Failure(Action action)
                {
                    try { action(); return null; }
                    catch (InvalidOperationException error) { return error.Message; }
                }
                void Reject()
                {
                    string before = Failure(() => fixture.RequireFormulaCatalog());
                    string after = Failure(() => fixture.ValidateFormulaCatalogForDraft());
                    Require(before != null && before == after, "Draft validation changed a catalog failure.");
                    failures++;
                }
                var modules = (List<CharacterSkillModuleRule>)typeof(CharacterSkillSystemSettingsSO)
                    .GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture);
                modules.Add(modules[0]); Reject(); modules.RemoveAt(modules.Count - 1);
                var savedPolicy = fixture.formulaPolicy;
                fixture.formulaPolicy = null; Reject(); fixture.formulaPolicy = savedPolicy;
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(fixture); }
        report = $"PASS_VALIDATED_DRAFT_POLICY; actualActors=2; skillKinds=3; draftComparisons={samples.Length}; policyFields=equal; catalogFailures={failures}; no queue/save/model change; reference=previous extra policy read plus unchanged current draft body";
        if (sharedEvidence)
            report = "PASS_SHARED_DRAFT_EVIDENCE; actualActors=2; skillKinds=3; fullDraftJson=equal; independentInitialization=equal; emptyEvidence=rejected; reference=current CreateDraft plus removed duplicate preparation; no cache/queue/save/model change";
        var policyBefore = new ProfilerMarker("Audit.DraftPolicy.CatalogTwice");
        var policyAfter = new ProfilerMarker("Audit.DraftPolicy.CatalogOnce");
        var draftBefore = new ProfilerMarker("Audit.DraftPolicy.DraftBefore");
        var draftAfter = new ProfilerMarker(ValidatedPolicyAfterName);
        int calls = 0, consumed = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); }
            else { Read(true); Read(false); }
            void Read(bool current)
            {
                if (!sharedEvidence)
                {
                    using ((current ? policyAfter : policyBefore).Auto())
                        for (int index = 0; index < 42; index++)
                            consumed += (current ? settings.ValidateFormulaCatalogForDraft() : ReadBefore()).FormulaVersion;
                }
                using ((current ? draftAfter : draftBefore).Auto())
                    foreach (var sample in samples) consumed += Create(sample, !current).rules.Count;
            }
        };
    }

    internal const string FormulaExactName = "Audit.FormulaCore.Exact", FormulaGeneralName = "Audit.FormulaCore.General";

    internal static Action CreateFormulaCoreProbe(IReadOnlyList<CharacterActor> population,
        ICharacterSkillGenerationService generator, CharacterSkillSystemSettingsSO settings,
        string inputPath, out string report)
    {
        string catalog = settings.formulaPolicy.RequireCatalogSha256();
        bool baseline = string.IsNullOrWhiteSpace(inputPath);
        JObject fixture;
        if (baseline)
        {
            var cases = new JArray();
            foreach (var actor in population.Where(a => a != null && a.Progression != null).Take(2))
            {
                var draft = generator.CreateDraft(actor.Progression, CharacterSkillKind.Active, 5);
                var offer = CharacterSkillFormulaGeneration.BuildModuleSelectionRequest(draft, settings, 0);
                var modules = offer.Offers.Where(o => o.Polarity == NarrativeFormulaModulePolarity.Positive)
                    .GroupBy(o => o.Capability.Descriptor.CapabilityId, StringComparer.Ordinal)
                    .Select(g => g.First().ModuleId).Take(2).ToArray();
                Require(modules.Length > 0, "Actual draft has no positive module.");
                var rule = draft.rules[0];
                var context = settings.formulaPolicy.RequireGenerationCostContext(rule.trigger, rule.target);
                for (int count = 1; count <= modules.Length; count++)
                    cases.Add(new JObject { ["moduleIds"] = new JArray(modules.Take(count)),
                        ["budget"] = draft.formulaBudget, ["triggerFrequency"] = context.TriggerFrequencyUnits,
                        ["guaranteed"] = context.GuaranteedProc,
                        ["targetCount"] = CharacterSkillAreaRules.ResolveCostTargetCount(rule.effectArea, rule.areaSize, context.TargetCount),
                        ["evidence"] = new JArray(offer.EvidenceFactIds) });
            }
            Require(cases.Count >= 2, "Formula baseline needs two actual drafts.");
            fixture = new JObject { ["catalog"] = catalog, ["cases"] = cases };
        }
        else fixture = JObject.Parse(System.IO.File.ReadAllText(inputPath));
        Require((string)fixture["catalog"] == catalog, "Frozen formula catalog differs.");
        var prepared = new List<(Func<bool, IReadOnlyList<NarrativeFormulaCandidate>> Run, JObject Case)>();
        string Fingerprint(IReadOnlyList<NarrativeFormulaCandidate> values) => JsonConvert.SerializeObject(values.Select(v => new {
            v.CanonicalSignature, v.CalculatedCost, v.PositiveCost, v.DrawbackId, v.DrawbackRequestedCredit, v.DrawbackCredit,
            affinityBits = BitConverter.DoubleToInt64Bits(v.AffinityScore), noveltyBits = BitConverter.DoubleToInt64Bits(v.NoveltyScore),
            v.EvidenceIds, v.ProminencePolicyVersion, v.PrimaryCapabilityId }));
        int nonemptyExact = 0;
        foreach (JObject item in (JArray)fixture["cases"])
        {
            var inputs = item["moduleIds"].ToObject<string[]>().Select(id =>
            {
                var descriptor = settings.RequireFormulaDescriptor(settings.FindModule(id));
                return new NarrativeFormulaCapabilityInput(descriptor, descriptor.NarrativeAffinity, 1d);
            }).ToArray();
            var context = new NarrativeFormulaGenerationCostContext((int)item["triggerFrequency"], (bool)item["guaranteed"], (int)item["targetCount"]);
            int budget = (int)item["budget"]; string[] evidence = item["evidence"].ToObject<string[]>();
            string primary = inputs[0].Descriptor.CapabilityId;
            IReadOnlyList<NarrativeFormulaCandidate> Run(bool exact) => exact
                ? NarrativeFormulaCore.OptimizeExactComposition(inputs, context, budget, evidence, primaryCapabilityId: primary)
                : NarrativeFormulaCore.OptimizeCompositions(inputs, context, budget, primary, evidence, maximumCapabilityCount: inputs.Length);
            foreach (bool exact in new[] { true, false })
            {
                var values = Run(exact); string result = Fingerprint(values); string key = exact ? "expectedExact" : "expectedGeneral";
                if (baseline) item[key] = result;
                else Require((string)item[key] == result, "Frozen formula outputs/order/metadata differ: " + key);
                if (exact && values.Count > 0) nonemptyExact++;
            }
            prepared.Add((Run, item));
        }
        Require(nonemptyExact >= 2, "Formula cases must include actual nonempty exact solutions.");
        fixture["status"] = baseline ? "BASELINE_FORMULA_INPUTS_CAPTURED" : "PASS_FROZEN_FORMULA_OUTPUTS";
        fixture["nonemptyExactCases"] = nonemptyExact;
        report = fixture.ToString();
        var exactMarker = new ProfilerMarker(FormulaExactName); var generalMarker = new ProfilerMarker(FormulaGeneralName);
        int remaining = 6;
        return () =>
        {
            if (remaining-- <= 0) return;
            foreach (var sample in prepared)
            foreach (bool exact in new[] { true, false })
            {
                IReadOnlyList<NarrativeFormulaCandidate> values;
                using ((exact ? exactMarker : generalMarker).Auto()) values = sample.Run(exact);
                Require((string)sample.Case[exact ? "expectedExact" : "expectedGeneral"] == Fingerprint(values),
                    "Formula output changed within the frozen input probe.");
            }
        };
    }

    internal static Action CreatePreparedPolicyProbe(IReadOnlyList<CharacterActor> population,
        ICharacterSkillGenerationService generator, CharacterSkillSystemSettingsSO settings, out string report)
    {
        var samples = new List<(CharacterActor Actor, CharacterSkillDraft Draft)>();
        foreach (var actor in population.Where(actor => actor != null && actor.Progression != null).Take(2))
        {
            string owner = JsonConvert.SerializeObject(actor.Progression.GrowthState);
            foreach (var kind in new[] { CharacterSkillKind.Active, CharacterSkillKind.Passive })
            {
                var draft = generator.CreateDraft(actor.Progression, kind, kind == CharacterSkillKind.Active ? 5 : 1);
                var policy = settings.RequireFormulaPolicyForDraft();
                int expectedBudget = CharacterSkillFormulaGeneration.CalculateNarrativeBudget(
                    actor.Progression, settings, draft.outcomeEvidenceBindings);
                int actualBudget = CharacterSkillFormulaGeneration.CalculateNarrativeBudget(
                    actor.Progression, settings, draft.outcomeEvidenceBindings, policy);
                Require(expectedBudget == actualBudget, "Prepared skill policy changed the narrative budget.");
                var expected = draft.Clone(); var actual = draft.Clone();
                CharacterSkillFormulaGeneration.InitializeModuleSelection(
                    actor.Progression, expected, settings, draft.outcomeEvidenceBindings);
                CharacterSkillFormulaGeneration.InitializeModuleSelection(
                    actor.Progression, actual, settings, draft.outcomeEvidenceBindings, policy);
                Require(JsonConvert.SerializeObject(expected) == JsonConvert.SerializeObject(actual),
                    "Prepared skill policy changed offers, evidence or mechanics.");
                samples.Add((actor, draft));
            }
            Require(owner == JsonConvert.SerializeObject(actor.Progression.GrowthState),
                "Prepared skill-policy query changed the progression owner.");
        }
        Require(samples.Count == 4, "Skill policy comparison requires two actual actors.");
        report = "PASS_PREPARED_SKILL_POLICY; actualActors=2; active/passive=4; budget/offers/evidence/mechanics=equal; progression=unchanged";
        var before = new ProfilerMarker(ReuseBeforeName); var after = new ProfilerMarker(ReuseAfterName);
        return () => {
            foreach (var sample in samples)
            {
                var policy = settings.RequireFormulaPolicyForDraft();
                var expected = sample.Draft.Clone(); var actual = sample.Draft.Clone();
                int oldBudget, newBudget;
                using (before.Auto())
                {
                    oldBudget = CharacterSkillFormulaGeneration.CalculateNarrativeBudget(
                        sample.Actor.Progression, settings, sample.Draft.outcomeEvidenceBindings);
                    CharacterSkillFormulaGeneration.InitializeModuleSelection(
                        sample.Actor.Progression, expected, settings, sample.Draft.outcomeEvidenceBindings);
                }
                using (after.Auto())
                {
                    newBudget = CharacterSkillFormulaGeneration.CalculateNarrativeBudget(
                        sample.Actor.Progression, settings, sample.Draft.outcomeEvidenceBindings, policy);
                    CharacterSkillFormulaGeneration.InitializeModuleSelection(
                        sample.Actor.Progression, actual, settings, sample.Draft.outcomeEvidenceBindings, policy);
                }
                Require(oldBudget == newBudget, "Paired skill-policy budgets disagree.");
            }
        };
    }

    internal const string BeforeName="Audit.SkillPolicy.Before",AfterName="Audit.SkillPolicy.After",ColdName="Audit.SkillPolicy.Cold",ChangeName="Audit.SkillPolicy.Change";
    private static readonly ProfilerMarker Before=new(BeforeName),After=new(AfterName),Cold=new(ColdName),Change=new(ChangeName),Setup=new("Audit.SkillPolicy.Setup");
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private static readonly FieldInfo Slot=typeof(CharacterSkillCapabilityFormulaDefinition).GetField("validationSnapshot",Flags);
    private static readonly FieldInfo[] Fields=typeof(CharacterSkillDrawbackCapabilityDefinition).GetFields(BindingFlags.Instance|BindingFlags.Public);
    private static readonly Func<NarrativeFormulaCapabilityDescriptor,string> View=(Func<NarrativeFormulaCapabilityDescriptor,string>)typeof(DefinitionValidationReuseVerifier)
        .GetMethod("View",BindingFlags.Static|BindingFlags.NonPublic).CreateDelegate(typeof(Func<NarrativeFormulaCapabilityDescriptor,string>));
    private static long consumed;
    private static Action BindCatalog(CharacterSkillSystemSettingsSO s)=>(Action)s.GetType().GetMethod("ValidateFormulaCatalogForDraft",Flags).CreateDelegate(typeof(Action),s);
    private static Func<NarrativeFormulaStrengthPolicy> BindPolicy(CharacterSkillSystemSettingsSO s)=>(Func<NarrativeFormulaStrengthPolicy>)s.GetType().GetMethod("RequireFormulaPolicyForDraft",Flags).CreateDelegate(typeof(Func<NarrativeFormulaStrengthPolicy>),s);
    private static Func<IReadOnlyList<string>> BindDefinition(CharacterSkillDrawbackCapabilityDefinition d)=>(Func<IReadOnlyList<string>>)d.GetType().GetMethod("ValidateDefinitionForDraft",Flags).CreateDelegate(typeof(Func<IReadOnlyList<string>>),d);
    private static CharacterSkillSystemSettingsSO[] Authored()=>AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterSkillSystemSettingsSO>();
    private static IEnumerable<CharacterSkillCapabilityFormulaDefinition> Formulas(CharacterSkillSystemSettingsSO s)=>s.Modules.Where(x=>x?.formula!=null).Select(x=>x.formula)
        .Concat(s.DrawbackCapabilities.Where(x=>x?.formula!=null).Select(x=>x.formula)).Distinct();
    private static void Clear(CharacterSkillSystemSettingsSO s){foreach(var f in Formulas(s))Slot.SetValue(f,null);}
    private static SkillDrawbackB51Reference Reference(CharacterSkillDrawbackCapabilityDefinition d)
    {var copy=new SkillDrawbackB51Reference();foreach(var field in Fields)typeof(SkillDrawbackB51Reference).GetField(field.Name).SetValue(copy,field.GetValue(d));return copy;}
    private static CharacterSkillDrawbackCapabilityDefinition Clone(CharacterSkillDrawbackCapabilityDefinition d)=>new()
    {
        drawbackId=d.drawbackId,capabilityId=d.capabilityId,displayName=d.displayName,description=d.description,applicationKind=d.applicationKind,effectDefinition=d.effectDefinition,
        statDeltaPerCredit=d.statDeltaPerCredit,maximumCredit=d.maximumCredit,allowedKinds=d.allowedKinds?.ToList(),allowedTriggers=d.allowedTriggers?.ToList(),domainAffinities=d.domainAffinities?.ToList(),
        formula=JsonConvert.DeserializeObject<CharacterSkillCapabilityFormulaDefinition>(JsonConvert.SerializeObject(d.formula))
    };

    internal static JObject VerifyControlled()
    {
        Require(Fields.Select(x=>x.Name).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual("drawbackId capabilityId displayName description applicationKind effectDefinition statDeltaPerCredit allowedKinds allowedTriggers domainAffinities maximumCredit formula".Split(' ').OrderBy(x=>x,StringComparer.Ordinal)),"Drawback input inventory changed.");
        var sources=Authored();Require(sources.Length>0,"Skill settings missing.");int definitions=0,definitionErrors=0,formulas=0,formulaErrors=0;var owners=new JArray();
        foreach(var source in sources)
        {
            var settings=UnityEngine.Object.Instantiate(source);
            try
            {
                Clear(settings);var reference=new SkillPolicyDraftB51Reference(settings);Action current=BindCatalog(settings);var policy=BindPolicy(settings);
                string frozen=JsonUtility.ToJson(settings);string original=Capture(()=>{reference.ValidateCatalog();return "OK";});
                Require(original==Capture(()=>{current();return "OK";}),"Complete B51 catalog validation changed.");
                var p1=policy();var p2=policy();Require(!ReferenceEquals(p1,p2)&&JsonConvert.SerializeObject(p1)==JsonConvert.SerializeObject(settings.RequireFormulaPolicy()),"Public/fresh strength policy changed.");
                owners.Add(Inventory(settings));
                foreach(var authored in settings.DrawbackCapabilities)
                {
                    var first=authored.RequireFormulaDescriptor();var second=authored.RequireFormulaDescriptor();
                    Require(!ReferenceEquals(first,second)&&View(first)==View(second),"Public drawback descriptor stopped returning fresh values.");
                    foreach(var test in Mutations(settings))
                    {
                        var d=Clone(authored);var read=BindDefinition(d);read();test.Change(d);
                        string expected=Capture(()=>JsonConvert.SerializeObject(Reference(d).ValidateDefinition()));string actual=Capture(()=>JsonConvert.SerializeObject(read()));
                        Require(expected==actual,"Complete drawback field/error order changed: "+test.Name);definitions++;
                        if(expected!="value:[]")definitionErrors++;
                        Require(actual==Capture(()=>JsonConvert.SerializeObject(read())),"Repeated invalid definition was hidden by a constructor proof.");
                    }
                }
                var prototype=Clone(settings.DrawbackCapabilities[0]);
                var tests=(IEnumerable<(string Name,Action<CharacterSkillCapabilityFormulaDefinition> Change)>)typeof(DefinitionValidationReuseVerifier).GetMethod("Mutations",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                foreach(var test in tests)
                {
                    var d=Clone(prototype);d.formula=(CharacterSkillCapabilityFormulaDefinition)typeof(DefinitionValidationReuseVerifier).GetMethod("Prototype",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                    d.formula.formatterId=d.CapabilityId;d.formula.applicatorId=d.CapabilityId;d.formula.parameterRanges[0].minimumUnits=1;d.formula.parameterRanges[0].maximumUnits=d.MaximumCredit;
                    var read=BindDefinition(d);Require(read().Count==0,"Controlled drawback prototype was not valid.");
                    object previous=Slot.GetValue(d.formula);var descriptor=(NarrativeFormulaCapabilityDescriptor)previous.GetType().GetProperty("Descriptor",Flags).GetValue(previous);string held=View(descriptor);
                    test.Change(d.formula);string expected=Capture(()=>JsonConvert.SerializeObject(Reference(d).ValidateDefinition()));string actual=Capture(()=>JsonConvert.SerializeObject(read()));
                    Require(expected==actual,"Drawback formula mutation changed original errors: "+test.Name);formulas++;if(expected!="value:[]")formulaErrors++;
                    Require(View(descriptor)==held,"Held descriptor changed after formula mutation.");
                }
                Require(frozen==JsonUtility.ToJson(settings)&&Slot.IsNotSerialized,"Policy proof changed serialized authoring.");
                var clone=UnityEngine.Object.Instantiate(settings);try{Require(Formulas(clone).All(f=>Slot.GetValue(f)==null),"Constructor proofs leaked through Unity serialization.");}finally{UnityEngine.Object.DestroyImmediate(clone);}
            }
            finally{UnityEngine.Object.DestroyImmediate(settings);}
        }
        var measured=UnityEngine.Object.Instantiate(sources[0]);
        try
        {
            var before=new SkillPolicyDraftB51Reference(measured);Action after=BindCatalog(measured);after();
            var cpu=Measure(()=>{before.ValidateCatalog();consumed++;},()=>{after();consumed++;},8);
            return new JObject{["status"]="PASS_SKILL_POLICY_DRAFT_CONTROLLED",["authored_settings"]=sources.Length,["drawback_field_comparisons"]=definitions,["matched_nonempty_or_thrown_definition_errors"]=definitionErrors,
                ["formula_mutation_comparisons"]=formulas,["matched_formula_error_lists"]=formulaErrors,["all12drawback_fields_and_formula14axis6synergy2_covered"]=true,["public_descriptor_and_strength_policy_fresh"]=true,
                ["serialized_authoring_unchanged"]=true,["unity_clone_does_not_carry_proofs"]=true,["full_policy_domain_harmfulness_credit_magnitude_checks_preserved"]=true,
                ["actual_cache_owners"]=owners,["maximum_slots_per_formula"]=1,["maximum_entries"]=128,["maximum_characters"]=8192,["warm_catalog_cpu"]=cpu,["allocationMeasured"]=false,
                ["scope"]="Complete frozen B51 drawback class and B51 module-reuse catalog. Formula construction only is memoized after prior domain checks have no errors; all error lists/checks run again. Existing32formula slots/bounds, no new cache field/index. CPU8catalogs x8alternating pairs; preparation/serialization outside timing. Exact authored retained bytes not recaptured."};
        }
        finally{UnityEngine.Object.DestroyImmediate(measured);}
    }

    internal static JObject VerifyActual(CharacterActor actor,ICharacterSkillGenerationService generator,ICharacterSkillSystemSettingsProvider provider)
    {
        string growth=JsonConvert.SerializeObject(actor.Progression.GrowthState),authored=JsonUtility.ToJson(provider.Settings);Clear(provider.Settings);
        var first=generator.CreateDraft(actor.Progression,CharacterSkillKind.Passive,1);var second=generator.CreateDraft(actor.Progression,CharacterSkillKind.Passive,1);
        Require(JsonConvert.SerializeObject(first)==JsonConvert.SerializeObject(second),"All32proof cold/warm draft RNG/request/mechanics changed.");
        Require(growth==JsonConvert.SerializeObject(actor.Progression.GrowthState)&&authored==JsonUtility.ToJson(provider.Settings),"Actual draft construction changed growth/authoring.");
        var result=VerifyControlled();result["status"]="PASS_SKILL_POLICY_DRAFT_ACTUAL";result["same_actual_cold_warm_draft"]=true;result["progression_and_authored_unchanged"]=true;
        result["live_settings_cache_owners"]=Inventory(provider.Settings);result["actual_draft_request_key"]=first.requestKey;
        result["actual_scope"]="Actual scene generator, passive level1 detached draft twice after clearing all module+drawback proof slots; no RequestDraft/registration/LLM dispatch.";return result;
    }

    internal static Action CreateRawProbe()
    {
        var settings=Authored()[0];var reference=new SkillPolicyDraftB51Reference(settings);Action current=BindCatalog(settings);current();bool reverse=false;
        return ()=>
        {
            CharacterSkillSystemSettingsSO cold,changed;Action coldCall,changeCall;
            using(Setup.Auto())
            {cold=UnityEngine.Object.Instantiate(settings);changed=UnityEngine.Object.Instantiate(settings);Clear(cold);Clear(changed);coldCall=BindCatalog(cold);changeCall=BindCatalog(changed);changeCall();changed.DrawbackCapabilities[0].formula.narrativeAffinity+=.125f;}
            try
            {
                for(int i=0;i<5;i++)if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
                using(Cold.Auto()){coldCall();consumed++;}using(Change.Auto()){changeCall();consumed++;}
            }
            finally{using(Setup.Auto()){UnityEngine.Object.DestroyImmediate(cold);UnityEngine.Object.DestroyImmediate(changed);}}
            reverse=!reverse;
        };
        void Run(bool reuse){using((reuse?After:Before).Auto()){if(reuse)current();else reference.ValidateCatalog();consumed++;}}
    }

    private static JObject Inventory(CharacterSkillSystemSettingsSO s)
    {
        var all=Formulas(s).ToArray();int slots=0;long entries=0,characters=0;
        foreach(var f in all)
        {
            if(Slot.GetValue(f)==null)continue;slots++;
            long count=(long)f.appliedParameterIds.Count+f.affinityKeys.Count+f.conflictGroups.Count+f.forbiddenSynergies.Count+f.parameterRanges.Count+f.pairSynergyCosts.Count;
            string id=s.DrawbackCapabilities.FirstOrDefault(d=>ReferenceEquals(d?.formula,f))?.CapabilityId
                ??CharacterSkillModuleCapabilityRegistry.Require(s.Modules.First(m=>ReferenceEquals(m?.formula,f))).CapabilityId;
            long text=id.Length+f.formatterId.Length+f.applicatorId.Length+f.appliedParameterIds.Concat(f.affinityKeys).Concat(f.conflictGroups).Concat(f.forbiddenSynergies).Sum(x=>(long)x.Length)
                +f.parameterRanges.Sum(x=>(long)x.parameterId.Length)+f.pairSynergyCosts.Sum(x=>(long)x.otherCapabilityId.Length);
            Require(count<=128&&text<=8192,"Constructor proof budget exceeded.");entries+=count;characters+=text;
        }
        return new JObject{["module_formulas"]=s.Modules.Count,["drawback_formulas"]=s.DrawbackCapabilities.Count,["unique_formula_owners"]=all.Length,["retained_slots"]=slots,["retained_input_entries"]=entries,["retained_input_characters"]=characters,["exact_managed_retained_bytes_measured"]=false};
    }
    private static IEnumerable<(string Name,Action<CharacterSkillDrawbackCapabilityDefinition> Change)> Mutations(CharacterSkillSystemSettingsSO settings)
    {
        foreach(string field in new[]{"drawbackId","capabilityId","displayName","description"})foreach(string value in new[]{(string)null,""," "," qa:changed "})
        {string name=field,text=value;yield return (name+":"+(text??"null"),d=>typeof(CharacterSkillDrawbackCapabilityDefinition).GetField(name).SetValue(d,text));}
        foreach(int value in new[]{0,1,2,3,int.MaxValue}){int n=value;yield return ("credit:"+n,d=>d.maximumCredit=n);}
        yield return ("kind-unknown",d=>d.applicationKind=(CharacterSkillDrawbackApplicationKind)int.MaxValue);
        yield return ("kind-swap",d=>d.applicationKind=d.applicationKind==CharacterSkillDrawbackApplicationKind.EquippedStat?CharacterSkillDrawbackApplicationKind.WorkCooldownDays:CharacterSkillDrawbackApplicationKind.EquippedStat);
        yield return ("effect-null",d=>d.effectDefinition=null);yield return ("effect-replace",d=>d.effectDefinition=settings.DrawbackCapabilities.First(x=>x.effectDefinition!=null).effectDefinition);
        foreach(float value in new[]{-1f,-0f,0f,float.Epsilon,.49f,float.NaN,float.PositiveInfinity}){float n=value;yield return ("delta:"+BitConverter.SingleToInt32Bits(n),d=>d.statDeltaPerCredit=n);}
        yield return ("allowedKinds-null",d=>d.allowedKinds=null);yield return ("allowedKinds-empty",d=>d.allowedKinds.Clear());yield return ("allowedKinds-duplicate",d=>d.allowedKinds.Add(d.allowedKinds[0]));
        yield return ("allowedTriggers-null",d=>d.allowedTriggers=null);yield return ("allowedTriggers-empty",d=>d.allowedTriggers.Clear());yield return ("allowedTriggers-duplicate",d=>d.allowedTriggers.Add(d.allowedTriggers[0]));
        yield return ("domains-null",d=>d.domainAffinities=null);yield return ("domains-empty",d=>d.domainAffinities.Clear());yield return ("domains-duplicate",d=>d.domainAffinities.Add(d.domainAffinities[0]));
        yield return ("formula-null",d=>d.formula=null);yield return ("multiple-errors",d=>{d.drawbackId="";d.allowedKinds=null;d.maximumCredit=3;d.formula=null;});
    }
    private static JArray Measure(Action before,Action after,int calls)
    {
        for(int i=0;i<16;i++){before();after();}var rows=new JArray();
        for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {
            bool reuse=(turn==0)==((pair&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<calls;i++)if(reuse)after();else before();
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            rows.Add(new JObject{["pair"]=pair,["variant"]=reuse?"reuse":"b51",["calls"]=calls,["ms"]=ms,["gen0"]=GC.CollectionCount(0)-gc});
        }
        return rows;
    }
    private static string Capture(Func<string> action){try{return "value:"+action();}catch(Exception error){return "error:"+error.GetType().FullName+":"+(error as ArgumentException)?.ParamName+":"+error.Message;}}
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
}
#endif
