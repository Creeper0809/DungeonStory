#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class RevisionKeyCacheElisionVerifier
{
    internal const string HitBeforeName="Audit.KeyCache.Elision.Hit.Before",HitAfterName="Audit.KeyCache.Elision.Hit.After";
    internal const string MissBeforeName="Audit.KeyCache.Elision.Miss.Before",MissAfterName="Audit.KeyCache.Elision.Miss.After";
    internal const string MixedBeforeName="Audit.KeyCache.Elision.Mixed.Before",MixedAfterName="Audit.KeyCache.Elision.Mixed.After";
    private static readonly ProfilerMarker[] Markers={new(HitBeforeName),new(HitAfterName),new(MissBeforeName),new(MissAfterName),new(MixedBeforeName),new(MixedAfterName)};
    private static readonly ProfilerMarker Setup=new("Audit.KeyCache.Elision.Setup");
    private const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    private delegate CharacterDerivedStatsSnapshot Project(CharacterActor actor,IReadOnlyDictionary<string,float> values,GameplayEffectContext context,IGameplayEffectSource[] sources);
    private static long consumed;
    private static Project Bind(CharacterDerivedStatsSnapshotProjector owner)=>(Project)typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("ProjectCaptured",Fields).CreateDelegate(typeof(Project),owner);
    private static T Read<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Fields).GetValue(owner);
    private static IDictionary Cache(object owner)=>Read<IDictionary>(owner,"cache");
    private static IEqualityComparer<object> Comparer()=>(IEqualityComparer<object>)typeof(CharacterDerivedStatsSnapshotProjector)
        .GetNestedType("RevisionKeyComparer",BindingFlags.NonPublic).GetField("Instance",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
    private static CharacterDerivedStatsSnapshotProjector Clone(CharacterDerivedStatsSnapshotProjector owner)=>new(
        Read<IGameContentDefinitionSource>(owner,"content"),Read<ICharacterEquipmentGameplayEffectSourceQuery>(owner,"equipment"),
        Read<ICharacterTransientGameplayEffectSourceQuery>(owner,"transient"),Read<ExtremeTraitRuntime>(owner,"extremeTraits"),
        Read<IGameClock>(owner,"gameClock"),Read<ICharacterSurgicalPartGameplayEffectSourceQuery>(owner,"surgicalParts"));

    internal static JObject VerifyControlled()
    {
        var comparer=Comparer();int comparisons=0;
        var texts=new List<string>{"","\0","x","😀","\ud800","\udfff","한글|:0","a\0b","costarring","liquid"};
        foreach(int length in new[]{255,256,257,511,512,513,8191,8192,8193,20000})
            texts.Add(new string(Enumerable.Range(0,length).Select(i=>(char)((i*7919)%65536)).ToArray()));
        foreach(string text in texts)foreach(int capacity in new[]{1,16,1024})
        {
            var builder=new StringBuilder(capacity);foreach(char value in text)builder.Append(value);
            var other=new StringBuilder(1);foreach(char value in text)other.Append(value);
            foreach(object left in new object[]{text,builder})foreach(object right in new object[]{text,other})
            {
                Require(comparer.Equals(left,right)&&comparer.GetHashCode(left)==comparer.GetHashCode(right),"Equal UTF16 key/hash changed across chunk boundaries.");comparisons++;
            }
            for(int at=0;at<text.Length;at+=Math.Max(1,text.Length/9))
            {
                char saved=other[at];other[at]=(char)(saved^1);
                Require(!comparer.Equals(text,other)&&!comparer.Equals(other,builder),"Full ordinal comparison accepted a different UTF16 code unit.");comparisons+=2;other[at]=saved;
            }
            var dictionary=new Dictionary<object,int>(comparer){{text,7}};
            Require(dictionary.TryGetValue(builder,out int found)&&found==7,"Builder lookup lost a string entry.");
            builder.Append('z');Require(!dictionary.ContainsKey(builder)&&dictionary.ContainsKey(text),"Borrowed builder escaped into retained keys.");comparisons+=2;
        }
        Require(comparer.GetHashCode("costarring")==comparer.GetHashCode("liquid")&&!comparer.Equals("costarring","liquid"),"Known FNV1a32 collision was not verified.");
        var collision=new Dictionary<object,int>(comparer){{"costarring",1},{"liquid",2}};
        Require(collision[new StringBuilder("costarring")]==1&&collision[new StringBuilder("liquid")]==2,"Equal hashes merged different ordinal keys.");
        Require(comparer.Equals(null,null)&&!comparer.Equals(null,"")&&!comparer.Equals("",null),"Null equality changed.");
        return new JObject{["status"]="PASS_KEY_CACHE_ELISION_CONTROLLED",["comparisons"]=comparisons,["known_true_hash_collision"]="costarring/liquid",
            ["known_collision_hash"]=unchecked((uint)comparer.GetHashCode("costarring")).ToString("x8"),["chunk_capacities"]=new JArray(1,16,1024),
            ["bounded_builder_lengths"]=new JArray(0,1,255,256,257,511,512,513,8191,8192),["private_comparer_long_compatibility_lengths"]=new JArray(8193,20000),
            ["production_builder_lookup_maximum_characters"]=8192,["long_string_uses_original_ordinal_hash"]=true,["full_ordinal_collision_check"]=true,["stored_keys_remain_strings"]=true,
            ["scope"]="Private comparer via reflection; UTF16 including NUL/unpaired surrogates and copied-window boundaries. Real projector collision/mutation/error/clear/long/reentrancy tests run in actual scene separately."};
    }

    internal static JObject VerifyActual(CharacterActor actor,CharacterDerivedStatsSnapshotProjector original)
    {
        var definition=ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        try
        {
            definition.Configure(1,"effect:qa:cache-elision",GameplayEffectTargetIds.MoveSpeed,default,default,GameplayEffectSourceKind.All,default,float.MinValue,float.MaxValue);
            var binding=new GameplayEffectBinding{bindingId="binding:qa:cache-elision",definition=definition,value=.25f};
            var source=new Source(new[]{binding});var sources=new IGameplayEffectSource[]{source};var values=Values(1);var context=new GameplayEffectContext();
            var cases=new JArray();int comparisons=0,failures=0;
            var pair=new Pair(original);var first=Compare(pair,values,context,sources);
            var hit=Compare(pair,values,context,sources);Require(ReferenceEquals(first,hit),"Warm hit lost current snapshot identity.");cases.Add("cold-hit-and-held-output");
            values[GameplayEffectTargetIds.MoveSpeed]=2;Compare(pair,values,context,sources);cases.Add("base-value-miss");
            var changed=new GameplayEffectContext(new[]{"qa:elision:condition"});Compare(pair,values,changed,sources);cases.Add("condition-miss");
            binding.value=.5f;Compare(pair,values,changed,sources);cases.Add("binding-miss");
            int count=Cache(pair.Current).Count;var sentinel=new InvalidOperationException("qa:key-getter-failure");source.Error=sentinel;
            Require(ReferenceEquals(Catch(()=>pair.Before(actor,values,changed,sources)),sentinel)&&ReferenceEquals(Catch(()=>pair.After(actor,values,changed,sources)),sentinel),"Failed key getter exception identity changed.");
            Require(Cache(pair.Current).Count==count&&Cache(pair.Previous).Count==count,"Failed getter published a key.");failures++;
            source.Error=null;Compare(pair,values,changed,sources);cases.Add("getter-failure-and-retry");
            binding.value=.25f;values[GameplayEffectTargetIds.MoveSpeed]=1;
            Require(ReferenceEquals(first,Compare(pair,values,context,sources)),"Restored input did not hit the original snapshot.");cases.Add("restore-original-input");
            pair=new Pair(original);CharacterDerivedStatsSnapshot oldest=null;
            for(int i=0;i<513;i++)
            {
                var result=Compare(pair,Values(i+1),context,sources);if(i==0)oldest=result;
                Require(Cache(pair.Current).Count==(i<512?i+1:1),"512-entry clear boundary changed.");
            }
            var reread=Compare(pair,Values(1),context,sources);Require(!ReferenceEquals(oldest,reread)&&oldest.RevisionKey==reread.RevisionKey,"Clear did not recompute the same key.");cases.Add("513-distinct-clear-and-recompute");
            pair=new Pair(original,true);
            for(int i=0;i<32;i++){Compare(pair,Values(i+1),context,sources);Compare(pair,Values(i+1),context,sources);}
            Require(Cache(pair.Current).Count==32,"Forced hash collisions merged different projector keys.");cases.Add("all-hash-collisions-exact-results");
            pair=new Pair(original);source.Id=new string('L',20000);
            var longFirst=Compare(pair,values,context,sources);Require(longFirst.RevisionKey.Length>8192&&ReferenceEquals(longFirst,Compare(pair,values,context,sources)),"Long string key compatibility changed.");
            Require(Read<StringBuilder>(pair.Current,"revisionKeyBuffer")==null,"Oversized scratch builder was retained.");cases.Add("long-key-original-string-path");source.Id="qa:cache-elision";
            pair=new Pair(original);var nestedValues=Values(9);var empty=Array.Empty<IGameplayEffectSource>();
            source.OnEffects=()=>{source.OnEffects=null;consumed+=pair.Before(actor,nestedValues,context,empty).RevisionKey.Length;};
            var oldOuter=pair.Before(actor,values,context,sources);
            source.OnEffects=()=>{source.OnEffects=null;consumed+=pair.After(actor,nestedValues,context,empty).RevisionKey.Length;};
            var newOuter=pair.After(actor,values,context,sources);Same(oldOuter,newOuter);comparisons++;
            Require(Cache(pair.Current).Count==Cache(pair.Previous).Count&&Cache(pair.Current).Count==2,"Nested key getter changed publication or builder leasing.");CheckKeys(pair);cases.Add("reentrant-getter-distinct-builder");
            var actualSources=original.CollectSources(actor).ToArray();pair=new Pair(original);
            Compare(pair,values,context,actualSources);Compare(pair,values,context,actualSources);cases.Add("actual-captured-source-values-and-trace");
            var cpu=Measure(actor,original,actualSources,"actual");
            var longSources=new IGameplayEffectSource[]{new LongSource(actualSources[0])};
            foreach(var row in Measure(actor,original,longSources,"long-key"))cpu.Add(row);
            return new JObject{["status"]="PASS_KEY_CACHE_ELISION_ACTUAL",["cases"]=cases,["comparisons"]=comparisons,["matched_failures"]=failures,["capacity_distinct_inputs"]=513,
                ["actual_source_count"]=actualSources.Length,["key_characters"]=pair.Before(actor,values,context,actualSources).RevisionKey.Length,["cpu"]=cpu,
                ["stored_keys_are_strings"]=true,["large_key_materialization_preserved"]=true,["allocationMeasured"]=false,
                ["scope"]="Detached current and frozen B48 complete ProjectCaptured/key/append reference; same read-only actual scene dependencies/actor. Complete key/values/contribution fields/order checked outside timing. CPU per16 complete captured projections with fresh caches, alternating8pairs, separate JIT warmup. Model/GPU/full-run rate not measured."};

            CharacterDerivedStatsSnapshot Compare(Pair target,IReadOnlyDictionary<string,float> input,GameplayEffectContext state,IGameplayEffectSource[] captured)
            {
                source.Calls.Clear();var before=target.Before(actor,input,state,captured);string oldCalls=string.Join("|",source.Calls);source.Calls.Clear();
                var after=target.After(actor,input,state,captured);Require(oldCalls==string.Join("|",source.Calls),"Source getter order/count changed.");Same(before,after);CheckKeys(target);comparisons++;return after;
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(definition);}
    }

    internal static Action CreateRawProbe(CharacterActor actor,CharacterDerivedStatsSnapshotProjector original)
    {
        var sources=original.CollectSources(actor).ToArray();var context=new GameplayEffectContext();var inputs=Inputs(8);bool reverse=false;
        return ()=>
        {
            for(int scenario=0;scenario<3;scenario++)
            {
                Pair pair;
                using(Setup.Auto())
                {
                    pair=new Pair(original);Warm(pair,actor,context,sources,inputs,scenario);
                }
                if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
                void Run(bool current)
                {
                    using(Markers[scenario*2+(current?1:0)].Auto())
                        Consume(current?pair.After:pair.Before,actor,context,sources,inputs,scenario,8);
                }
            }
            reverse=!reverse;
        };
    }

    private static JArray Measure(CharacterActor actor,CharacterDerivedStatsSnapshotProjector original,IGameplayEffectSource[] sources,string shape)
    {
        var inputs=Inputs(16);var context=new GameplayEffectContext();var rows=new JArray();
        var jit=new Pair(original);for(int i=0;i<32;i++){Consume(jit.Before,actor,context,sources,inputs,0,16);Consume(jit.After,actor,context,sources,inputs,0,16);}
        foreach(int scenario in new[]{0,1,2})for(int sample=0;sample<8;sample++)
        {
            var pair=new Pair(original);Warm(pair,actor,context,sources,inputs,scenario);
            for(int turn=0;turn<2;turn++)
            {
                bool current=(turn==0)==((sample&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
                Consume(current?pair.After:pair.Before,actor,context,sources,inputs,scenario,16);
                double milliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                rows.Add(new JObject{["shape"]=shape,["scenario"]=scenario==0?"warm-hit":scenario==1?"distinct-miss":"mixed-50percent",["pair"]=sample,["variant"]=current?"builder":"b48",["calls"]=16,["ms"]=milliseconds,["gen0"]=GC.CollectionCount(0)-gc});
            }
        }
        return rows;
    }
    private static void Warm(Pair pair,CharacterActor actor,GameplayEffectContext context,IGameplayEffectSource[] sources,Dictionary<string,float>[] inputs,int scenario)
    {
        // Warm scratch capacity independently of the measured cache outcomes.
        // The distinct -1 input remains a miss for every measured input.
        var scratch=Values(-1);consumed+=pair.Before(actor,scratch,context,sources).RevisionKey.Length;consumed+=pair.After(actor,scratch,context,sources).RevisionKey.Length;
        if(scenario==0){consumed+=pair.Before(actor,inputs[0],context,sources).RevisionKey.Length;consumed+=pair.After(actor,inputs[0],context,sources).RevisionKey.Length;}
    }
    private static void Consume(Project project,CharacterActor actor,GameplayEffectContext context,IGameplayEffectSource[] sources,Dictionary<string,float>[] inputs,int scenario,int calls)
    {for(int i=0;i<calls;i++)consumed+=project(actor,inputs[scenario==0?0:scenario==1?i:i/2],context,sources).RevisionKey.Length;}
    private static Dictionary<string,float>[] Inputs(int count)=>Enumerable.Range(1,count).Select(value=>Values(value)).ToArray();
    private static Dictionary<string,float> Values(float value)=>new(){{GameplayEffectTargetIds.MoveSpeed,value}};
    private static void CheckKeys(Pair pair)
    {
        Require(Cache(pair.Current).Count==Cache(pair.Previous).Count&&Cache(pair.Current).Count<=512,"Cache count diverged.");
        foreach(object key in Cache(pair.Current).Keys)Require(key is string,"A temporary builder was retained in the cache.");
    }
    private static void Same(CharacterDerivedStatsSnapshot left,CharacterDerivedStatsSnapshot right)
    {
        Require(left.RevisionKey==right.RevisionKey&&left.Values.Count==right.Values.Count,"Snapshot key/value shape changed.");
        foreach(var value in left.Values)Require(right.Values.TryGetValue(value.Key,out float other)&&value.Value.Equals(other),"Projected value changed.");
        var before=left.Contributions;var after=right.Contributions;Require(before.Count==after.Count,"Contribution count changed.");
        for(int i=0;i<before.Count;i++)
        {
            var a=before[i];var b=after[i];Require(a.EffectId==b.EffectId&&a.Source.Equals(b.Source)&&a.BindingId==b.BindingId&&a.AuthoredValue.Equals(b.AuthoredValue)
                &&a.AppliedValue.Equals(b.AppliedValue)&&a.Suppressed==b.Suppressed&&a.SuppressionReason==b.SuppressionReason&&ReferenceEquals(a.Definition,b.Definition),"Contribution value/order/definition changed.");
        }
    }
    private static Exception Catch(Action action){try{action();return null;}catch(Exception error){return error;}}
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private sealed class Pair
    {
        internal readonly RevisionKeyCacheB48Reference Previous;
        internal readonly CharacterDerivedStatsSnapshotProjector Current;
        internal readonly Project Before,After;
        internal Pair(CharacterDerivedStatsSnapshotProjector original,bool collide=false)
        {
            Previous=new(Read<ExtremeTraitRuntime>(original,"extremeTraits"),Read<IGameClock>(original,"gameClock"));Current=Clone(original);
            if(collide)typeof(CharacterDerivedStatsSnapshotProjector).GetField("cache",Fields).SetValue(Current,new Dictionary<object,CharacterDerivedStatsSnapshot>(new ConstantHashComparer()));
            Before=Previous.ProjectCaptured;After=Bind(Current);
        }
    }
    private sealed class ConstantHashComparer:IEqualityComparer<object>
    {
        private readonly IEqualityComparer<object> ordinal=Comparer();
        public new bool Equals(object left,object right)=>ordinal.Equals(left,right);
        public int GetHashCode(object key)=>0;
    }
    private sealed class Source:IGameplayEffectSource
    {
        private readonly IReadOnlyList<GameplayEffectBinding> effects;internal readonly List<string> Calls=new();
        internal Exception Error;internal Action OnEffects;internal string Id="qa:cache-elision";
        internal Source(IReadOnlyList<GameplayEffectBinding> effects){this.effects=effects;}
        public GameplayEffectSourceRef SourceRef{get{Calls.Add("source");return new(GameplayEffectSourceKind.Equipment,Id);}}
        public IReadOnlyList<GameplayEffectBinding> Effects{get{Calls.Add("effects");OnEffects?.Invoke();return Error==null?effects:throw Error;}}
    }
    private sealed class LongSource:IGameplayEffectSource
    {
        internal LongSource(IGameplayEffectSource source)
        {SourceRef=new(source.SourceRef.Kind,new string('L',20000));Effects=source.Effects;}
        public GameplayEffectSourceRef SourceRef{get;}
        public IReadOnlyList<GameplayEffectBinding> Effects{get;}
    }
}
#endif
