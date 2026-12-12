#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class RevisionKeyCacheOutcomeVerifier
{
    internal const string HitName="Audit.KeyCache.FixedHit",MissName="Audit.KeyCache.FixedMiss";
    private static readonly ProfilerMarker FixedHit=new(HitName),FixedMiss=new(MissName),Setup=new("Audit.KeyCache.Setup");
    private delegate CharacterDerivedStatsSnapshot Project(CharacterActor actor,IReadOnlyDictionary<string,float> values,GameplayEffectContext context,IGameplayEffectSource[] sources);
    private static long consumed;
    private static Project Bind(CharacterDerivedStatsSnapshotProjector owner)=>(Project)typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("ProjectCaptured",BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate(typeof(Project),owner);

    internal static JObject VerifyActual(CharacterActor actor,CharacterDerivedStatsSnapshotProjector original)
    {
        var definition=ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        try
        {
            definition.Configure(1,"effect:qa:cache-outcome",GameplayEffectTargetIds.MoveSpeed,default,default,GameplayEffectSourceKind.All,default,float.MinValue,float.MaxValue);
            var binding=new GameplayEffectBinding{bindingId="binding:qa:cache-outcome",definition=definition,value=.25f};
            var source=new Source(new[]{binding});var sources=new IGameplayEffectSource[]{source};
            var owner=CloneOwner(original);Project project=Bind(owner);var values=new Dictionary<string,float>{{GameplayEffectTargetIds.MoveSpeed,1f}};var context=new GameplayEffectContext();
            var cases=new JArray();Require(CacheCount(owner)==0,"Detached cache was not initially empty.");
            var first=project(actor,values,context,sources);float heldValue=first.Get(GameplayEffectTargetIds.MoveSpeed);string heldKey=first.RevisionKey;
            Require(CacheCount(owner)==1&&ReferenceEquals(first,project(actor,values,context,sources)),"Cold-to-hit cache identity changed.");cases.Add("cold-then-identical-hit");
            values[GameplayEffectTargetIds.MoveSpeed]=2f;var baseChanged=project(actor,values,context,sources);
            Require(!ReferenceEquals(first,baseChanged)&&baseChanged.RevisionKey!=heldKey&&CacheCount(owner)==2,"Base value mutation reused an old key.");cases.Add("base-value-miss");
            var changedContext=new GameplayEffectContext(new[]{"qa:cache-outcome:condition"});var conditionChanged=project(actor,values,changedContext,sources);
            Require(!ReferenceEquals(baseChanged,conditionChanged)&&conditionChanged.RevisionKey!=baseChanged.RevisionKey&&CacheCount(owner)==3,"Condition mutation reused an old key.");cases.Add("condition-miss");
            binding.value=.5f;var bindingChanged=project(actor,values,changedContext,sources);
            Require(!ReferenceEquals(conditionChanged,bindingChanged)&&bindingChanged.RevisionKey!=conditionChanged.RevisionKey&&CacheCount(owner)==4,"Binding mutation reused an old key.");cases.Add("binding-miss");
            var error=new InvalidOperationException("qa:cache-key-getter-failure");source.Error=error;int count=CacheCount(owner);
            Exception caught=null;try{project(actor,values,changedContext,sources);}catch(Exception value){caught=value;}
            Require(ReferenceEquals(error,caught)&&CacheCount(owner)==count,"Failed key getter changed the cache or exception identity.");
            source.Error=null;Require(ReferenceEquals(bindingChanged,project(actor,values,changedContext,sources)),"Failed getter prevented same-input recovery.");cases.Add("getter-failure-and-retry");
            binding.value=.25f;values[GameplayEffectTargetIds.MoveSpeed]=1f;
            Require(ReferenceEquals(first,project(actor,values,context,sources))&&first.RevisionKey==heldKey&&first.Get(GameplayEffectTargetIds.MoveSpeed)==heldValue,"Held snapshot or original hit changed after mutations.");cases.Add("held-output-and-restored-key");
            owner=CloneOwner(original);project=Bind(owner);CharacterDerivedStatsSnapshot oldest=null;
            for(int i=0;i<513;i++)
            {
                values[GameplayEffectTargetIds.MoveSpeed]=i+1;var result=project(actor,values,context,sources);if(i==0)oldest=result;
                Require(CacheCount(owner)==(i<512?i+1:1),"Existing512-entry clear boundary changed.");
            }
            values[GameplayEffectTargetIds.MoveSpeed]=1f;var reread=project(actor,values,context,sources);
            Require(!ReferenceEquals(oldest,reread)&&oldest.RevisionKey==reread.RevisionKey&&CacheCount(owner)==2,"Cleared key did not recompute the same result.");cases.Add("512-then-clear-and-recompute");
            var actual=original.CollectSources(actor).ToArray();var shape=new JArray();
            foreach(var value in actual)
            {
                var effects=value.Effects;var id=value.SourceRef;
                shape.Add(new JObject{["type"]=value.GetType().FullName,["kind"]=(int)id.Kind,["sourceId"]=id.SourceId,["effectsType"]=effects?.GetType().FullName,["effectsCount"]=effects?.Count??0});
            }
            return new JObject{["status"]="PASS_KEY_CACHE_OUTCOME_PREPARED",["cases"]=cases,["capacity_distinct_inputs"]=513,["same_result_after_clear"]=true,["failed_key_does_not_publish"]=true,
                ["actual_source_shape"]=shape,["runtime_api"]=RuntimeApi(),["scope"]="Detached projector caches reuse read-only scene dependencies and actual actor. Synthetic source/base/context changes only. Source shape getters/count read outside hot scopes after checks; no world commands or source retention added. Natural outcomes measured separately."};
        }
        finally{UnityEngine.Object.DestroyImmediate(definition);}
    }

    internal static Action CreateRawProbe(CharacterActor actor,CharacterDerivedStatsSnapshotProjector original)
    {
        var owner=CloneOwner(original);Project project=Bind(owner);var sources=original.CollectSources(actor).ToArray();
        var fixedValues=new Dictionary<string,float>{{GameplayEffectTargetIds.MoveSpeed,1f}};
        var changingValues=new Dictionary<string,float>{{GameplayEffectTargetIds.MoveSpeed,2f}};var context=new GameplayEffectContext();int next=2;
        return ()=>{
            using(Setup.Auto())consumed+=project(actor,fixedValues,context,sources).RevisionKey.Length;
            using(FixedHit.Auto())for(int i=0;i<5;i++)consumed+=project(actor,fixedValues,context,sources).RevisionKey.Length;
            using(FixedMiss.Auto())for(int i=0;i<5;i++){changingValues[GameplayEffectTargetIds.MoveSpeed]=next++;consumed+=project(actor,changingValues,context,sources).RevisionKey.Length;}
        };
    }
    private static CharacterDerivedStatsSnapshotProjector CloneOwner(CharacterDerivedStatsSnapshotProjector owner)=>new(
        Read<IGameContentDefinitionSource>(owner,"content"),Read<ICharacterEquipmentGameplayEffectSourceQuery>(owner,"equipment"),
        Read<ICharacterTransientGameplayEffectSourceQuery>(owner,"transient"),Read<ExtremeTraitRuntime>(owner,"extremeTraits"),
        Read<IGameClock>(owner,"gameClock"),Read<ICharacterSurgicalPartGameplayEffectSourceQuery>(owner,"surgicalParts"));
    private static T Read<T>(object owner,string name)=>(T)owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(owner);
    private static int CacheCount(CharacterDerivedStatsSnapshotProjector owner)
    {object cache=Read<object>(owner,"cache");return (int)cache.GetType().GetProperty("Count").GetValue(cache);}
    private static JObject RuntimeApi()
    {
        var methods=typeof(StringBuilder).GetMethods(BindingFlags.Public|BindingFlags.Instance);
        return new JObject{["unityVersion"]=Application.unityVersion,["assembly"]=typeof(StringBuilder).Assembly.FullName,
            ["StringBuilder_GetChunks"]=methods.Any(value=>value.Name=="GetChunks"),
            ["StringBuilder_CopyToSpan"]=methods.Any(value=>value.Name=="CopyTo"&&value.GetParameters().Any(parameter=>parameter.ParameterType==typeof(Span<char>))),
            ["StringBuilder_CopyToArray"]=methods.Any(value=>value.Name=="CopyTo"&&value.GetParameters().Any(parameter=>parameter.ParameterType==typeof(char[]))),
            ["Dictionary_GetAlternateLookup"]=typeof(Dictionary<string,CharacterDerivedStatsSnapshot>).GetMethods().Any(value=>value.Name=="GetAlternateLookup"),
            ["matchingMethods"]=new JArray(methods.Where(value=>value.Name=="GetChunks"||value.Name=="CopyTo").Select(value=>value.ToString()))};
    }
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private sealed class Source:IGameplayEffectSource
    {
        private readonly IReadOnlyList<GameplayEffectBinding> effects;internal Exception Error;
        internal Source(IReadOnlyList<GameplayEffectBinding> effects){this.effects=effects;}
        public GameplayEffectSourceRef SourceRef=>new(GameplayEffectSourceKind.Equipment,"qa:cache-outcome");
        public IReadOnlyList<GameplayEffectBinding> Effects=>Error==null?effects:throw Error;
    }
}
#endif
