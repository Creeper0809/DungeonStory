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

internal static class PublicFactTupleOptimizationVerifier
{
    internal const string BeforeName="Audit.PublicFact.Normalize.Before",AfterName="Audit.PublicFact.Normalize.After";
    internal const string TupleBeforeName="Audit.PublicFact.Tuple.Before",TupleAfterName="Audit.PublicFact.Tuple.After";
    private static readonly ProfilerMarker Before=new(BeforeName),After=new(AfterName),TupleBefore=new(TupleBeforeName),TupleAfter=new(TupleAfterName);
    private delegate string Tuple(string domain,string fact,string subject);
    private delegate NarrativePublicFact[] Normalize(IEnumerable<NarrativePublicFactInput> source,IReadOnlyCollection<NarrativePublicEntity> entities);
    private static long consumed;
    private static Tuple CurrentTuple()=>(Tuple)typeof(NarrativePublicContextFactory).GetMethod("BuildCanonicalFactTuple",BindingFlags.Static|BindingFlags.NonPublic).CreateDelegate(typeof(Tuple));
    private static Normalize CurrentNormalize()=>(Normalize)typeof(NarrativePublicContextFactory).GetMethod("NormalizeFacts",BindingFlags.Static|BindingFlags.NonPublic).CreateDelegate(typeof(Normalize));
    private static string Signature(NarrativePublicFact[] facts)=>JsonConvert.SerializeObject(facts)+"|tuples:"+string.Join("|",facts.Select(value=>(string)typeof(NarrativePublicFact)
        .GetProperty("CanonicalSourceTuple",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(value)));

    internal static JObject Verify()
    {
        Tuple oldTuple=PublicFactNormalizationB49Reference.BuildCanonicalFactTuple,newTuple=CurrentTuple();
        Normalize oldNormalize=PublicFactNormalizationB49Reference.NormalizeFacts,newNormalize=CurrentNormalize();
        int tuples=0,tupleFailures=0,normalizations=0,normalizationFailures=0;var corpus=new List<(string Domain,string Fact,string Subject)>();
        foreach(string value in new[]{null,""," ","x"," padded ","a#1:;|\0","가😀","\ud800","\udfff","\ud800\ud801","\r\n\t"})
        {corpus.Add((value,"fact","subject"));corpus.Add(("domain",value,"subject"));corpus.Add(("domain","fact",value));}
        foreach(int length in new[]{0,1,3,9,10,33,34,99,100,127,128,129,333,334,511,512,513})
        {corpus.Add((new string('가',length),"fact","subject"));corpus.Add(("domain",new string('가',length),"subject"));corpus.Add(("domain","fact",new string('가',length)));}
        var random=new System.Random(50);
        for(int i=0;i<192;i++)
        {
            string Text(int max){var chars=new char[random.Next(max+1)];for(int j=0;j<chars.Length;j++)chars[j]=(char)random.Next(65536);return new string(chars);}
            corpus.Add((Text(130),Text(514),Text(514)));
        }
        corpus.Add((null,null,null));corpus.Add((new string('d',129),null,new string('s',513)));
        var oldCulture=CultureInfo.CurrentCulture;
        try
        {
            foreach(var culture in Cultures())
            {
                CultureInfo.CurrentCulture=culture;
                foreach(var value in corpus)
                {
                    string expected=Capture(()=>oldTuple(value.Domain,value.Fact,value.Subject));
                    string actual=Capture(()=>newTuple(value.Domain,value.Fact,value.Subject));
                    Require(expected==actual,"Tuple text or validation error changed: "+culture.Name);tuples++;
                    if(expected.StartsWith("error:",StringComparison.Ordinal))tupleFailures++;
                    else Require(NarrativeInferenceHash.ComputeSha256Utf8(expected)==NarrativeInferenceHash.ComputeSha256Utf8(actual),"Tuple digest changed.");
                }
            }
        }
        finally{CultureInfo.CurrentCulture=oldCulture;}
        var snapshots=((IEnumerable<NarrativePublicContextMaterialSnapshot>)typeof(PublicContextHashOptimizationVerifier)
            .GetMethod("StoredSnapshots",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null)).ToArray();
        Require(snapshots.Length>0,"Original stored public-context corpus is empty.");
        NarrativePublicContextMaterial representative=null;int savedTuples=0;
        foreach(var snapshot in snapshots)
        {
            string frozen=JsonConvert.SerializeObject(snapshot);var material=NarrativePublicContextFactory.Restore(snapshot);
            Require(material.SemanticHash==snapshot.semanticHash&&frozen==JsonConvert.SerializeObject(snapshot),"Stored semantic hash/input isolation changed.");
            representative??=material;var inputs=Inputs(material);var entities=material.Entities.ToArray();Compare(inputs,entities);
            foreach(var value in inputs)
            {Require(oldTuple(value.Domain,value.OriginalFactId,value.SourceSubjectId)==newTuple(value.Domain,value.OriginalFactId,value.SourceSubjectId),"Original saved fact tuple changed.");savedTuples++;}
        }
        var baseInput=Inputs(representative)[0];var entitySet=representative.Entities.ToArray();
        foreach(int count in new[]{0,1,2,24,128})Compare(Enumerable.Range(0,count).Select(i=>Copy(baseInput,fact:"qa:"+i)).ToArray(),entitySet);
        Compare(null,entitySet);Compare(new NarrativePublicFactInput[]{null},entitySet);
        Compare(new[]{Copy(baseInput,fact:"duplicate"),Copy(baseInput,fact:" duplicate ")},entitySet);
        Compare(new[]{Copy(baseInput,fact:"\ud800"),Copy(baseInput,fact:"\ud801")},entitySet);
        foreach(var value in new[]{Copy(baseInput,domain:""),Copy(baseInput,fact:new string('x',513)),Copy(baseInput,text:" "),
            Copy(baseInput,lastDay:-1),Copy(baseInput,category:(NarrativePublicFactCategory)int.MinValue),Copy(baseInput,subject:"qa:unresolved"),Copy(baseInput,outcome:"qa:mismatch")})Compare(new[]{value},entitySet);
        Compare(new[]{baseInput},null);
        var benchmarkInputs=Inputs(representative);var benchmarkEntities=representative.Entities.ToArray();
        var cpu=Measure(()=>Consume(oldNormalize,benchmarkInputs,benchmarkEntities),()=>Consume(newNormalize,benchmarkInputs,benchmarkEntities),16);
        var tupleCpu=Measure(()=>consumed+=oldTuple(baseInput.Domain,baseInput.OriginalFactId,baseInput.SourceSubjectId).Length,
            ()=>consumed+=newTuple(baseInput.Domain,baseInput.OriginalFactId,baseInput.SourceSubjectId).Length,512);
        return new JObject{["status"]="PASS_PUBLIC_FACT_TUPLE_AND_NORMALIZATION",["tuple_comparisons"]=tuples,["matched_tuple_errors"]=tupleFailures,
            ["stored_contexts"]=snapshots.Length,["stored_fact_tuples"]=savedTuples,["normalization_comparisons"]=normalizations,["matched_normalization_errors"]=normalizationFailures,
            ["known_utf8_replacement_collision_rejected"]=true,["original_complete_fact_fields_order_and_canonical_tuple_equal"]=true,["stored_snapshot_unmodified"]=true,
            ["representative_fact_count"]=benchmarkInputs.Length,["representative_tuple_characters"]=newTuple(baseInput.Domain,baseInput.OriginalFactId,baseInput.SourceSubjectId).Length,
            ["normalization_cpu"]=cpu,["tuple_cpu"]=tupleCpu,["allocationMeasured"]=false,["retained_cache_added"]=false,
            ["scope"]="B49 exact full NormalizeFacts and helper bodies, same immutable canonical inputs from original saved contexts. CPU16completeNormalizeFacts or512single tuples, alternating8pairs; delegate binding/input creation/serialization outside timing. Complete Restore current saved hashes validated; no before-after full-Restore/whole-game CPU claim."};

        void Compare(IEnumerable<NarrativePublicFactInput> input,IReadOnlyCollection<NarrativePublicEntity> entities)
        {
            string expected=Capture(()=>Signature(oldNormalize(input,entities))),actual=Capture(()=>Signature(newNormalize(input,entities)));
            Require(expected==actual,"Complete fact normalization value/order/error changed.");normalizations++;if(expected.StartsWith("error:",StringComparison.Ordinal))normalizationFailures++;
        }
    }

    internal static Action CreateRawProbe(NarrativePublicContextMaterial material)
    {
        Tuple oldTuple=PublicFactNormalizationB49Reference.BuildCanonicalFactTuple,newTuple=CurrentTuple();Normalize oldNormalize=PublicFactNormalizationB49Reference.NormalizeFacts,newNormalize=CurrentNormalize();
        var inputs=Inputs(material);var entities=material.Entities.ToArray();var input=inputs[0];
        Require(Signature(oldNormalize(inputs,entities))==Signature(newNormalize(inputs,entities)),"Raw complete normalization inputs differ.");
        for(int i=0;i<16;i++){Consume(oldNormalize,inputs,entities);Consume(newNormalize,inputs,entities);consumed+=oldTuple(input.Domain,input.OriginalFactId,input.SourceSubjectId).Length;consumed+=newTuple(input.Domain,input.OriginalFactId,input.SourceSubjectId).Length;}
        bool reverse=false;
        return ()=>
        {
            for(int i=0;i<5;i++)if(reverse){Run(true);Run(false);}else{Run(false);Run(true);}
            if(reverse){Primitive(true);Primitive(false);}else{Primitive(false);Primitive(true);}reverse=!reverse;
        };
        void Run(bool current){using((current?After:Before).Auto())Consume(current?newNormalize:oldNormalize,inputs,entities);}
        void Primitive(bool current)
        {using((current?TupleAfter:TupleBefore).Auto())for(int i=0;i<10;i++)consumed+=(current?newTuple:oldTuple)(input.Domain,input.OriginalFactId,input.SourceSubjectId).Length;}
    }

    private static void Consume(Normalize normalize,NarrativePublicFactInput[] input,NarrativePublicEntity[] entities)
    {var result=normalize(input,entities);consumed+=result.Length;if(result.Length>0)consumed+=result[0].FactId.Length;}
    private static NarrativePublicFactInput[] Inputs(NarrativePublicContextMaterial material)=>material.PublicFacts.Select(value=>new NarrativePublicFactInput(
        value.Domain,value.OriginalFactId,value.SourceSubjectId,value.Text,value.Priority,value.Category,value.SubjectId,value.Outcome,value.LastDay,value.Count,value.MilestoneCount,
        value.TotalValueDecimal.Length==0?null:decimal.Parse(value.TotalValueDecimal,CultureInfo.InvariantCulture),value.EventData)).ToArray();
    private static NarrativePublicFactInput Copy(NarrativePublicFactInput value,string domain=null,string fact=null,string text=null,int? lastDay=null,NarrativePublicFactCategory? category=null,string subject=null,string outcome=null)=>new(
        domain??value.Domain,fact??value.OriginalFactId,value.SourceSubjectId,text??value.Text,value.Priority,category??value.Category,subject??value.PublicSubjectId,outcome??value.Outcome,
        lastDay??value.LastDay,value.Count,value.MilestoneCount,value.TotalValue,value.EventData);
    private static JArray Measure(Action before,Action after,int calls)
    {
        for(int i=0;i<32;i++){before();after();}var rows=new JArray();
        for(int pair=0;pair<8;pair++)for(int turn=0;turn<2;turn++)
        {
            bool current=(turn==0)==((pair&1)==0);int gc=GC.CollectionCount(0);long start=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int i=0;i<calls;i++)if(current)after();else before();
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            rows.Add(new JObject{["pair"]=pair,["variant"]=current?"direct":"b49",["calls"]=calls,["ms"]=ms,["gen0"]=GC.CollectionCount(0)-gc});
        }
        return rows;
    }
    private static IEnumerable<CultureInfo> Cultures()
    {
        yield return CultureInfo.InvariantCulture;foreach(string name in new[]{"en-US","ko-KR","fr-FR","ar-SA"})yield return CultureInfo.GetCultureInfo(name);
        var custom=(CultureInfo)CultureInfo.GetCultureInfo("ar-SA").Clone();custom.NumberFormat.NativeDigits=Enumerable.Range(0,10).Select(value=>char.ConvertFromUtf32(0x1D7CE+value)).ToArray();yield return custom;
    }
    private static string Capture(Func<string> action){try{return "value:"+action();}catch(Exception error){return "error:"+error.GetType().FullName+":"+(error as ArgumentException)?.ParamName+":"+error.Message;}}
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
}
#endif
