#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class SkillDraftCatalogValidationVerifier
{
    internal const string BeforeName="Audit.SkillCatalog.Before",AfterName="Audit.SkillCatalog.After",ColdName="Audit.SkillCatalog.Cold",ChangeName="Audit.SkillCatalog.Change";
    private static readonly ProfilerMarker Before=new(BeforeName),After=new(AfterName),Cold=new(ColdName),Change=new(ChangeName),Setup=new("Audit.SkillCatalog.Setup");
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private static readonly FieldInfo Slot=typeof(CharacterSkillCapabilityFormulaDefinition).GetField("validationSnapshot",Flags);
    private static readonly FieldInfo ModuleSlot=typeof(CharacterSkillSystemSettingsSO).GetField("modules",Flags);
    private static readonly Func<NarrativeFormulaCapabilityDescriptor,string> View=(Func<NarrativeFormulaCapabilityDescriptor,string>)typeof(DefinitionValidationReuseVerifier)
        .GetMethod("View",BindingFlags.Static|BindingFlags.NonPublic).CreateDelegate(typeof(Func<NarrativeFormulaCapabilityDescriptor,string>));
    private static long consumed;
    private static Action Bind(CharacterSkillSystemSettingsSO settings)=>(Action)settings.GetType().GetMethod("ValidateFormulaCatalogForDraft",Flags).CreateDelegate(typeof(Action),settings);
    private static Func<CharacterSkillModuleRule,NarrativeFormulaCapabilityDescriptor> BindChild(CharacterSkillSystemSettingsSO settings)=>(Func<CharacterSkillModuleRule,NarrativeFormulaCapabilityDescriptor>)settings.GetType()
        .GetMethod("RequireFormulaDescriptorForValidation",Flags).CreateDelegate(typeof(Func<CharacterSkillModuleRule,NarrativeFormulaCapabilityDescriptor>),settings);
    private static string Catalog(IEnumerable<NarrativeFormulaCapabilityDescriptor> values)=>string.Join("\n",values.Select(View));
    private static CharacterSkillSystemSettingsSO[] Authored()=>AcquiredTraitEffectValidationDebugScenarios.Definitions<CharacterSkillSystemSettingsSO>();
    private static void Clear(CharacterSkillSystemSettingsSO settings)
    {foreach(var module in settings.Modules.Where(value=>value?.formula!=null))Slot.SetValue(module.formula,null);}

    internal static JObject VerifyControlled()
    {
        var sources=Authored();Require(sources.Length>0,"Authored skill settings missing.");int mutations=0,failures=0,catalogCases=0;var owners=new JArray();
        foreach(var source in sources)
        {
            var settings=UnityEngine.Object.Instantiate(source);
            try
            {
                Clear(settings);var reference=new SkillDraftCatalogB50Reference(settings);Action current=Bind(settings);var child=BindChild(settings);
                string frozen=JsonUtility.ToJson(settings);string expected=Catalog(reference.RequireFormulaCatalog());
                current();Require(expected==Catalog(settings.RequireFormulaCatalog()),"Original full catalog changed.");
                var first=settings.RequireFormulaCatalog();var second=settings.RequireFormulaCatalog();
                Require(first.Count==second.Count&&first.Zip(second,(a,b)=>!ReferenceEquals(a,b)&&View(a)==View(b)).All(value=>value),"Public catalog stopped returning fresh independent descriptors.");
                foreach(var module in settings.Modules)
                {
                    var a=settings.RequireFormulaDescriptor(module);var b=child(module);var c=child(module);
                    Require(!ReferenceEquals(a,b)&&View(a)==View(b)&&ReferenceEquals(b,c),"Internal constructor proof/public isolation mismatch.");
                }
                Require(frozen==JsonUtility.ToJson(settings)&&Slot.IsNotSerialized,"Draft validation changed serialized settings.");
                owners.Add(Inventory(settings));
                var target=settings.Modules[0];var authoredFormula=target.formula;
                try
                {
                    var cases=(IEnumerable<(string Name,Action<CharacterSkillCapabilityFormulaDefinition> Change)>)typeof(DefinitionValidationReuseVerifier)
                        .GetMethod("Mutations",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                    foreach(var test in cases)
                    {
                        var formula=(CharacterSkillCapabilityFormulaDefinition)typeof(DefinitionValidationReuseVerifier).GetMethod("Prototype",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                        string id=CharacterSkillModuleCapabilityRegistry.Require(target).CapabilityId;formula.formatterId=id;formula.applicatorId=id;target.formula=formula;
                        var held=child(target);string heldView=View(held);object previous=Slot.GetValue(formula);test.Change(formula);
                        string before=Capture(()=>View(reference.RequireFormulaDescriptor(target))),after=Capture(()=>View(child(target)));
                        Require(before==after,"Definition mutation changed full descriptor/error: "+test.Name);mutations++;
                        if(before.StartsWith("error:",StringComparison.Ordinal)){Require(ReferenceEquals(previous,Slot.GetValue(formula)),"Failed formula replaced a valid constructor proof.");failures++;}
                        Require(View(held)==heldView,"Input mutation changed held immutable descriptor.");
                    }
                }
                finally{target.formula=authoredFormula;}
                foreach(var test in CatalogMutations())
                {
                    var candidate=UnityEngine.Object.Instantiate(source);
                    try
                    {
                        var old=new SkillDraftCatalogB50Reference(candidate);Action validate=Bind(candidate);validate();test.Change(candidate);
                        string before=Capture(()=>{old.RequireFormulaCatalog();return "OK";}),after=Capture(()=>{validate();return "OK";});
                        Require(before==after,"Policy/module/relationship failure changed: "+test.Name);catalogCases++;
                        Require(after==Capture(()=>{validate();return "OK";}),"Repeated catalog failure/hit changed.");
                    }
                    finally{UnityEngine.Object.DestroyImmediate(candidate);}
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(settings);}
        }
        var benchmark=UnityEngine.Object.Instantiate(sources[0]);
        try
        {
            var reference=new SkillDraftCatalogB50Reference(benchmark);Action current=Bind(benchmark);current();
            var cpu=Measure(()=>consumed+=reference.RequireFormulaCatalog().Count,()=>{current();consumed++;},8);
            return new JObject{["status"]="PASS_SKILL_DRAFT_CATALOG_CONTROLLED",["authored_settings"]=sources.Length,["raw_mutation_comparisons"]=mutations,["matched_formula_errors"]=failures,
                ["catalog_boundary_comparisons"]=catalogCases,["public_fresh_and_immutable_isolation"]=true,["serialized_settings_unchanged"]=true,["constructor_cache_field_unchanged"]=true,
                ["catalog_policy_registry_mirror_relationships_rechecked"]=true,["actual_cache_owners"]=owners,["maximum_slots_per_formula"]=1,["maximum_entries"]=128,["maximum_characters"]=8192,
                ["warm_catalog_cpu"]=cpu,["allocationMeasured"]=false,["scope"]="Complete frozen B50 catalog/descriptor/relations reference.109raw-field mutations plus complete policy/list/relation boundaries; the5separate capability arguments are checked by the original B44 suite. Existing constructor-proof implementation/bounds retained; catalog-valid result is never cached. Public descriptor/catalog construction remains fresh. CPU8complete catalogs x8alternating pairs, preparation/serialization outside timing; new authored slots are counted, exact retained bytes not recaptured."};
        }
        finally{UnityEngine.Object.DestroyImmediate(benchmark);}
    }

    internal static JObject VerifyActual(CharacterActor actor,ICharacterSkillGenerationService generator,ICharacterSkillSystemSettingsProvider provider)
    {
        Require(actor?.Progression!=null&&generator!=null&&provider?.Settings!=null,"Actual draft dependencies missing.");
        string growth=JsonConvert.SerializeObject(actor.Progression.GrowthState);string authored=JsonUtility.ToJson(provider.Settings);Clear(provider.Settings);
        var cold=generator.CreateDraft(actor.Progression,CharacterSkillKind.Passive,1);var warm=generator.CreateDraft(actor.Progression,CharacterSkillKind.Passive,1);
        Require(JsonConvert.SerializeObject(cold)==JsonConvert.SerializeObject(warm),"Cold/warm actual draft request/RNG/mechanics changed.");
        Require(growth==JsonConvert.SerializeObject(actor.Progression.GrowthState)&&authored==JsonUtility.ToJson(provider.Settings),"Read-only draft construction changed progression or authored settings.");
        var control=VerifyControlled();control["status"]="PASS_SKILL_DRAFT_CATALOG_ACTUAL";control["same_actual_cold_warm_draft"]=true;control["progression_and_authored_serialization_unchanged"]=true;
        control["actual_draft_request_key"]=cold.requestKey;control["actual_draft_kind"]=cold.kind.ToString();control["actual_draft_rule_count"]=cold.rules.Count;
        control["live_settings_cache_owners"]=Inventory(provider.Settings);control["actual_scope"]="Real scene generator CreateDraft only, controlled passive level1 twice, deterministic detached drafts equal; no RequestDraft/LLM dispatch or draft registration. Natural creation markers observed separately.";
        return control;
    }

    internal static Action CreateRawProbe()
    {
        var settings=Authored()[0];var reference=new SkillDraftCatalogB50Reference(settings);Action current=Bind(settings);current();bool reverse=false;
        return ()=>
        {
            CharacterSkillSystemSettingsSO cold,changed;Action coldCall,changeCall;
            using(Setup.Auto())
            {
                cold=UnityEngine.Object.Instantiate(settings);changed=UnityEngine.Object.Instantiate(settings);Clear(cold);Clear(changed);
                coldCall=Bind(cold);changeCall=Bind(changed);changeCall();changed.Modules[0].formula.baseCost++;
            }
            try
            {
                for(int i=0;i<5;i++)if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
                using(Cold.Auto()){coldCall();consumed++;}using(Change.Auto()){changeCall();consumed++;}
            }
            finally{using(Setup.Auto()){UnityEngine.Object.DestroyImmediate(cold);UnityEngine.Object.DestroyImmediate(changed);}}
            reverse=!reverse;
        };
        void Run(bool reuse){using((reuse?After:Before).Auto())if(reuse){current();consumed++;}else consumed+=reference.RequireFormulaCatalog().Count;}
    }

    private static JObject Inventory(CharacterSkillSystemSettingsSO settings)
    {
        var formulas=settings.Modules.Where(value=>value?.formula!=null).Select(value=>value.formula).Distinct().ToArray();int retained=0;long entries=0,characters=0;
        foreach(var f in formulas)
        {
            if(Slot.GetValue(f)==null)continue;retained++;
            long count=(long)f.appliedParameterIds.Count+f.affinityKeys.Count+f.conflictGroups.Count+f.forbiddenSynergies.Count+f.parameterRanges.Count+f.pairSynergyCosts.Count;
            long text=f.formatterId.Length+f.applicatorId.Length+CharacterSkillModuleCapabilityRegistry.Require(settings.Modules.First(value=>ReferenceEquals(value.formula,f))).CapabilityId.Length
                +f.appliedParameterIds.Concat(f.affinityKeys).Concat(f.conflictGroups).Concat(f.forbiddenSynergies).Sum(value=>(long)value.Length)
                +f.parameterRanges.Sum(value=>(long)value.parameterId.Length)+f.pairSynergyCosts.Sum(value=>(long)value.otherCapabilityId.Length);
            Require(count<=128&&text<=8192,"Existing constructor proof retention budget exceeded.");entries+=count;characters+=text;
        }
        return new JObject{["formula_owners"]=formulas.Length,["retained_slots"]=retained,["retained_input_entries"]=entries,["retained_input_characters"]=characters,["exact_managed_retained_bytes_measured"]=false};
    }
    private static IEnumerable<(string Name,Action<CharacterSkillSystemSettingsSO> Change)> CatalogMutations()
    {
        yield return ("policy-null",s=>s.formulaPolicy=null);yield return ("policy-version",s=>s.formulaPolicy.formulaVersion=-1);
        yield return ("modules-null",s=>ModuleSlot.SetValue(s,null));yield return ("modules-empty",s=>ModuleSlot.SetValue(s,new List<CharacterSkillModuleRule>()));
        yield return ("modules-duplicate",s=>((List<CharacterSkillModuleRule>)s.Modules).Add(s.Modules[0]));
        yield return ("module-id-empty",s=>s.Modules[0].id="");yield return ("module-formula-null",s=>s.Modules[0].formula=null);
        yield return ("module-null-entry",s=>((List<CharacterSkillModuleRule>)s.Modules).Add(null));yield return ("module-reverse",s=>((List<CharacterSkillModuleRule>)s.Modules).Reverse());
        yield return ("pair-unknown",s=>s.Modules[0].formula.pairSynergyCosts.Add(new(){otherCapabilityId="capability:missing:qa",cost=1}));
        yield return ("forbidden-unknown",s=>s.Modules[0].formula.forbiddenSynergies.Add("capability:missing:qa"));
        yield return ("pair-asymmetric",s=>s.Modules[0].formula.pairSynergyCosts=new(){new(){otherCapabilityId=CharacterSkillModuleCapabilityRegistry.Require(s.Modules[1]).CapabilityId,cost=int.MaxValue}});
        yield return ("forbidden-asymmetric",s=>s.Modules[0].formula.forbiddenSynergies=new(){CharacterSkillModuleCapabilityRegistry.Require(s.Modules[1]).CapabilityId});
    }
    private static JArray Measure(Action before,Action after,int calls)
    {
        for(int i=0;i<16;i++){before();after();}var rows=new JArray();
        for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {
            bool reuse=(turn==0)==((pair&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<calls;i++)if(reuse)after();else before();
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            rows.Add(new JObject{["pair"]=pair,["variant"]=reuse?"reuse":"b50",["calls"]=calls,["ms"]=ms,["gen0"]=GC.CollectionCount(0)-gc});
        }
        return rows;
    }
    private static string Capture(Func<string> action){try{return "value:"+action();}catch(Exception error){return "error:"+error.GetType().FullName+":"+(error as ArgumentException)?.ParamName+":"+error.Message;}}
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
}
#endif
