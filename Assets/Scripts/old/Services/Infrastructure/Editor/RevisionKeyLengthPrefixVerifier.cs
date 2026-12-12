#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class RevisionKeyLengthPrefixVerifier
{
    internal const string BeforeName="Audit.RevisionKey.Length.Before",AfterName="Audit.RevisionKey.Length.After";
    internal const string CoreBeforeName="Audit.RevisionKey.Length.Core.Before",CoreAfterName="Audit.RevisionKey.Length.Core.After";
    private static readonly ProfilerMarker Before=new(BeforeName),After=new(AfterName),CoreBefore=new(CoreBeforeName),CoreAfter=new(CoreAfterName);
    private delegate string Key(CharacterActor actor,IReadOnlyList<IGameplayEffectSource> sources,IReadOnlyDictionary<string,float> values,GameplayEffectContext context);
    private delegate void Length(StringBuilder target,int length);
    private static long consumed;
    private static Key BindKey(CharacterDerivedStatsSnapshotProjector owner)=>(Key)typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("BuildRevisionKey",BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate(typeof(Key),owner);
    private static Length BindLength()=>(Length)typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("AppendLength",BindingFlags.Static|BindingFlags.NonPublic).CreateDelegate(typeof(Length));

    internal static JObject VerifyControlled()
    {
        var host=new GameObject("QA key length prefix");host.SetActive(false);
        var definition=ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();var condition=ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        var culture=CultureInfo.CurrentCulture;
        try
        {
            var actor=host.AddComponent<CharacterActor>();
            var owner=(CharacterDerivedStatsSnapshotProjector)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CharacterDerivedStatsSnapshotProjector));
            var reference=new RevisionKeyLengthPrefixReference();Key before=reference.BuildRevisionKey,after=BindKey(owner);Length original=RevisionKeyLengthPrefixReference.AppendLength,current=BindLength();
            var lengths=new HashSet<int>(Enumerable.Range(0,2048)){int.MaxValue,int.MaxValue-1,65535,65536,65537,99999,100000,999999999,1000000000};
            var random=new System.Random(47);for(int i=0;i<1024;i++)lengths.Add(random.Next());
            foreach(int power in new[]{10,100,1000,10000,100000,1000000,10000000,100000000,1000000000})foreach(int offset in new[]{-1,0,1})lengths.Add(power+offset);
            int prefixComparisons=0,keyComparisons=0,failures=0;var cultures=new JArray();
            var left=new StringBuilder(64);var right=new StringBuilder(64);
            definition.Configure(1,"effect:length|:😀","target:length",default,default,GameplayEffectSourceKind.All,default,float.MinValue,float.MaxValue);
            condition.Configure(1,"condition:length|:😀","QA");
            foreach(var testCulture in Cultures())
            {
                CultureInfo.CurrentCulture=testCulture;cultures.Add(testCulture.Name+":"+testCulture.NumberFormat.NativeDigits[0]);
                foreach(int length in lengths.OrderBy(value=>value))
                {
                    left.Clear();right.Clear();original(left,length);current(right,length);
                    Require(left.ToString()==right.ToString(),"Length prefix changed default integer formatting: "+length+"/"+testCulture.Name);
                    Require(right.Length<=10,"Nonnegative Int32 exceeded the verified ten-character bound.");prefixComparisons++;
                }
                foreach(int count in new[]{0,1,8,40,256})
                {
                    var rows=Enumerable.Range(0,count).Select(i=>new GameplayEffectBinding{bindingId=i%3==0?null:"binding:"+(i%5),definition=definition,condition=condition,value=i%2==0?float.Epsilon:-0f}).Reverse().ToList();
                    rows.Add(null);var trace=new List<string>();var source=new Source(new GameplayEffectSourceRef((GameplayEffectSourceKind)int.MinValue,"source:길이|:😀"),rows,trace);
                    var values=new Dictionary<string,float>(StringComparer.Ordinal){[""]=0,["target:😀|:"]=float.MaxValue,["nul\0key"]=float.NaN};
                    var context=new GameplayEffectContext(new[]{" z ","a","한글😀|:",null,"a"});
                    Compare(new[]{source},values,context,trace);Compare(new[]{source},values.Reverse().ToDictionary(pair=>pair.Key,pair=>pair.Value),context,trace);
                    rows.Reverse();Compare(new[]{source},values,context,trace);
                    if(count>0){var changed=rows.First(value=>value!=null);changed.bindingId=new string('x',10000);changed.value=float.NegativeInfinity;Compare(new[]{source},values,context,trace);}
                    Compare(new IGameplayEffectSource[]{null},values,context,trace);
                }
                Compare(Array.Empty<IGameplayEffectSource>(),null,new GameplayEffectContext(),new List<string>());
                Compare(Array.Empty<IGameplayEffectSource>(),new Dictionary<string,float>(),null,new List<string>());
            }
            CultureInfo.CurrentCulture=culture;
            var cpu=MeasurePrimitive(original,current);
            return new JObject{["status"]="PASS_REVISION_KEY_LENGTH_PREFIX_CONTROLLED",["prefix_comparisons"]=prefixComparisons,["full_key_comparisons"]=keyComparisons,["matched_failures"]=failures,
                ["cultures"]=cultures,["maximum_nonnegative_integer_characters"]=10,["utf16_null_empty_unicode_order_mutation_cases"]=true,["observed_source_getters_equal"]=true,
                ["existing_key_buffer_numeric_contracts_run_separately"]=true,["new_cache_fields"]=0,["primitive_cpu"]=cpu,["allocationMeasured"]=false,
                ["runtime"]=typeof(StringBuilder).Assembly.FullName,["scope"]="Default Int32 Append primitive and exact frozen B46 full key. Length domain0..Int32.MaxValue, including boundaries/random values; both delegates bound before measurement. No negative string/span lengths or arbitrary numeric format added."};

            void Compare(IReadOnlyList<IGameplayEffectSource> sources,IReadOnlyDictionary<string,float> values,GameplayEffectContext context,List<string> trace)
            {
                trace.Clear();string expected=Capture(()=>before(actor,sources,values,context));string calls=string.Join("|",trace);trace.Clear();
                string actual=Capture(()=>after(actor,sources,values,context));
                Require(expected==actual&&calls==string.Join("|",trace),"Full key/error/source getter order changed after length formatting.");
                keyComparisons++;if(expected.StartsWith("error:",StringComparison.Ordinal))failures++;
            }
        }
        finally{CultureInfo.CurrentCulture=culture;UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(definition);UnityEngine.Object.DestroyImmediate(condition);}
    }

    internal static JObject VerifyActual(CharacterActor actor,CharacterDerivedStatsSnapshotProjector owner)
    {
        var reference=new RevisionKeyLengthPrefixReference();Key before=reference.BuildRevisionKey,after=BindKey(owner);
        var sources=owner.CollectSources(actor).ToArray();var values=new Dictionary<string,float>{[GameplayEffectTargetIds.MoveSpeed]=1f};var context=new GameplayEffectContext();
        string expected=before(actor,sources,values,context);Require(expected==after(actor,sources,values,context),"Actual key text changed.");
        var first=owner.Project(actor,values,context);var held=first.RevisionKey;var second=owner.Project(actor,values,context);
        Require(ReferenceEquals(first,second)&&first.RevisionKey==held,"Existing snapshot cache identity changed.");
        Action previous=()=>consumed+=before(actor,sources,values,context).Length,current=()=>consumed+=after(actor,sources,values,context).Length;
        var cpu=Measure(previous,current,16);
        return new JObject{["status"]="PASS_REVISION_KEY_LENGTH_PREFIX_ACTUAL",["source_count"]=sources.Length,["key_characters"]=expected.Length,["same_key_and_cache_hit"]=true,
            ["cpu"]=cpu,["allocationMeasured"]=false,["scope"]="Same captured actual actor/source/value/context and frozen B46 full key; cache hit proven separately by actual Project calls. CPU/raw key generation is measured directly, no whole-game hit rate or FPS inference."};
    }

    internal static Action CreateRawProbe(CharacterActor actor,CharacterDerivedStatsSnapshotProjector owner)
    {
        var reference=new RevisionKeyLengthPrefixReference();Key before=reference.BuildRevisionKey,after=BindKey(owner);Length oldLength=RevisionKeyLengthPrefixReference.AppendLength,newLength=BindLength();
        var sources=owner.CollectSources(actor).ToArray();var values=new Dictionary<string,float>{[GameplayEffectTargetIds.MoveSpeed]=1f};var context=new GameplayEffectContext();
        var oldBuffer=new StringBuilder(64);var newBuffer=new StringBuilder(64);
        Require(before(actor,sources,values,context)==after(actor,sources,values,context),"Raw key inputs differ.");
        for(int i=0;i<16;i++){consumed+=before(actor,sources,values,context).Length;consumed+=after(actor,sources,values,context).Length;oldBuffer.Clear();newBuffer.Clear();oldLength(oldBuffer,12345);newLength(newBuffer,12345);}
        bool reverse=false;
        return ()=>{
            for(int i=0;i<5;i++)if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
            if(reverse){Core(true);Core(false);}else{Core(false);Core(true);}reverse=!reverse;
        };
        void Run(bool current){using((current?After:Before).Auto())consumed+=current?after(actor,sources,values,context).Length:before(actor,sources,values,context).Length;}
        void Core(bool current)
        {
            var buffer=current?newBuffer:oldBuffer;var append=current?newLength:oldLength;
            using((current?CoreAfter:CoreBefore).Auto()){buffer.Clear();for(int i=0;i<10;i++)append(buffer,12345);consumed+=buffer.Length;}
        }
    }

    private static JArray MeasurePrimitive(Length before,Length after)
    {
        var left=new StringBuilder(64);var right=new StringBuilder(64);
        Action previous=()=>{left.Clear();before(left,12345);consumed+=left.Length;},current=()=>{right.Clear();after(right,12345);consumed+=right.Length;};
        return Measure(previous,current,2000);
    }
    private static JArray Measure(Action before,Action after,int calls)
    {
        for(int i=0;i<16;i++){before();after();}var rows=new JArray();
        for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {
            bool current=(turn==0)==((pair&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<calls;i++)if(current)after();else before();
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            rows.Add(new JObject{["pair"]=pair,["variant"]=current?"span":"b46",["calls"]=calls,["ms"]=ms,["gen0"]=GC.CollectionCount(0)-gc});
        }
        return rows;
    }
    private static IEnumerable<CultureInfo> Cultures()
    {
        yield return CultureInfo.InvariantCulture;
        foreach(string name in new[]{"en-US","ko-KR","fr-FR","ar-SA"})yield return CultureInfo.GetCultureInfo(name);
        var custom=(CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();custom.NumberFormat.NegativeSign=new string('x',4096)+"|:😀";custom.NumberFormat.PositiveSign="positive|:😀";
        custom.NumberFormat.NaNSymbol="not-a-number|:😀";custom.NumberFormat.NativeDigits=Enumerable.Range(0,10).Select(value=>char.ConvertFromUtf32(0x1D7CE+value)).ToArray();yield return custom;
        var arabic=(CultureInfo)CultureInfo.GetCultureInfo("ar-SA").Clone();arabic.NumberFormat.NativeDigits=Enumerable.Range(0,10).Select(value=>((char)(0x660+value)).ToString()).ToArray();yield return arabic;
    }
    private static string Capture(Func<string> read){try{return "value:"+read();}catch(Exception error){return "error:"+error.GetType().FullName+":"+(error as ArgumentException)?.ParamName+":"+error.Message;}}
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private sealed class Source:IGameplayEffectSource
    {
        private readonly GameplayEffectSourceRef source;private readonly IReadOnlyList<GameplayEffectBinding> rows;private readonly List<string> trace;
        internal Source(GameplayEffectSourceRef source,IReadOnlyList<GameplayEffectBinding> rows,List<string> trace){this.source=source;this.rows=rows;this.trace=trace;}
        public GameplayEffectSourceRef SourceRef{get{trace.Add("source");return source;}}
        public IReadOnlyList<GameplayEffectBinding> Effects{get{trace.Add("effects");return rows;}}
    }
}
#endif
