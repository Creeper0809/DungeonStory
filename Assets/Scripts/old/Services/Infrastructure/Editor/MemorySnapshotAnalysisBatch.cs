#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

// Fixed package-version data adapter. Never opens the package's UI service,
// edits its cache, or treats snapshot addresses as pointers in this process.
[InitializeOnLoad]
public static class MemorySnapshotAnalysisBatch
{
    private const string Key = "DungeonStory.MemorySnapshotAnalysis.";
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Evidence = "Artifacts/QA/Optimization-20261106/implementation-verification-b31.json";
    private const string PostOptimizationEvidence = "Artifacts/QA/Optimization-20261106/b36-captures.json";
    private const string DefinitionValidationEvidence = "Artifacts/QA/Optimization-20261106/b44-definition-retention-capture.json";
    private static readonly Dictionary<(Type, string), MemberInfo> Members = new();
    private static IEnumerator work;
    private static object snapshot, reader;
    private static StreamWriter journal;
    private static bool finishing;
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);
    private static Assembly Package => AppDomain.CurrentDomain.GetAssemblies()
        .Single(value => value.GetName().Name == "Unity.MemoryProfiler.Editor");

    private class Aggregate { internal long Count, Bytes; }
    private sealed class ObjectRow
    {
        internal long Index, Canonical, Size;
        internal int Type;
        internal ulong Address;
    }
    private sealed class RootBucket : Aggregate
    {
        internal object Source;
    }

    static MemorySnapshotAnalysisBatch()
    {
        EditorApplication.update += Pump;
        Application.logMessageReceived += Observe;
    }
    public static void RequestEditorBaselineForBatch() => Request("editor-before-play");
    public static void RequestGameBaselineForBatch() => Request("game-baseline");
    public static void RequestPopulation100ForBatch() => Request("population-100");
    public static void RequestEditorAfterPlayForBatch() => Request("editor-after-play");
    public static void RequestPostOptimizationPopulation100ForBatch() => Request("population-100", PostOptimizationEvidence);
    public static void RequestPostOptimizationEditorAfterPlayForBatch() => Request("editor-after-play", PostOptimizationEvidence);
    public static void RequestDefinitionValidationForBatch() => Request("definition-retention", DefinitionValidationEvidence);
    public static void RequestCaptureForBatch()
    {
        string record = Environment.GetEnvironmentVariable("DUNGEONSTORY_MEMORY_CAPTURE_RECORD");
        Require(!string.IsNullOrWhiteSpace(record), "Memory analysis requires an explicit capture record.");
        Request((string)JObject.Parse(File.ReadAllText(record))["id"], record);
    }

    private static void Prepare()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification
            && !EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Memory analysis requires a fresh owned isolated Editor with no unsaved/playing scene.");
        Require(PackageInfo.GetAllRegisteredPackages().Single(value => value.name == "com.unity.memoryprofiler").version == "1.2.0",
            "The internal adapter requires exact Memory Profiler1.2.0.");
        SessionState.SetString(Key + "source", V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest());
        SessionState.SetString(Key + "errors", "");
        SessionState.SetBool(Key + "failed", false);
        SessionState.SetString(Key + "started", EditorApplication.timeSinceStartup.ToString("R", CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", "1");
    }

    public static void RunInteropForBatch()
    {
        Prepare();
        try { Write("memory-analysis-interop.json", Interop().ToString()); EditorApplication.Exit(0); }
        catch (Exception error)
        {
            Write("memory-analysis-interop-error.txt", error.ToString()); Debug.LogException(error); EditorApplication.Exit(1);
        }
    }

    private static JObject Interop()
    {
        Assembly package = Package;
        Type rowType = package.GetType("Unity.MemoryProfiler.Editor.ManagedObjectInfo", true);
        Type arrayType = package.GetType("Unity.MemoryProfiler.Editor.Containers.DynamicArray`1", true).MakeGenericType(rowType);
        ConstructorInfo constructor = arrayType.GetConstructors(Instance).Single(value => value.GetParameters().Length == 4);
        object persistent = Enum.Parse(constructor.GetParameters()[2].ParameterType, "Persistent");
        object array = constructor.Invoke(new[] { (object)0L, 2L, persistent, true });
        try
        {
            MethodInfo push = arrayType.GetMethods(Instance).Single(value => value.Name == "Push" && !value.IsGenericMethod);
            for (int i = 0; i < 2; i++)
            {
                object row = Activator.CreateInstance(rowType);
                rowType.GetField("Size", Instance).SetValue(row, (long)(32 + 32 * i));
                rowType.GetField("ITypeDescription", Instance).SetValue(row, 7 + i);
                rowType.GetField("ManagedObjectIndex", Instance).SetValue(row, (long)(13 + i));
                push.Invoke(array, new[] { row, Enum.Parse(push.GetParameters()[1].ParameterType, "Double"), false });
            }
            Require(Long(Read(array, "Count")) == 2, "Boxed native container mutation was not retained.");
            int count = 0;
            foreach (object row in Enumerate(array))
            {
                Require(Long(Read(row, "Size")) == 32 + 32 * count
                    && Convert.ToInt32(Read(row, "ITypeDescription")) == 7 + count
                    && Long(Read(row, "ManagedObjectIndex")) == 13 + count,
                    "Native container enumeration/boxed row fields changed.");
                count++;
            }
            Require(count == 2, "Native container enumeration count differs.");
        }
        finally { ((IDisposable)array).Dispose(); }
        Type connectionType = package.GetType("Unity.MemoryProfiler.Editor.ManagedConnection", true);
        Type blocksType = package.GetType("Unity.MemoryProfiler.Editor.Containers.BlockList`1", true).MakeGenericType(connectionType);
        object blocks = Activator.CreateInstance(blocksType, Instance, null, new object[] { 4, 4L }, CultureInfo.InvariantCulture);
        blocksType.GetMethod("Add", Instance).Invoke(blocks, new[] { Activator.CreateInstance(connectionType) });
        Require(Long(Read(blocks, "Count")) == 1 && ConnectionRows(blocks).Cast<object>().Count() == 1,
            "Connection block capacity was confused with valid count.");
        var groups = RootGroups();
        Require(groups.Count == 10 && groups.Keys.OrderBy(value => value).SequenceEqual(Enumerable.Range(0, 10).Select(value => (long)value)),
            "Pinned root mapper group layout changed.");
        return new JObject { ["status"] = "PASS_MEMORY_READER_INTEROP", ["package"] = "1.2.0",
            ["nativeRowsCompared"] = 2, ["connectionValidRowsCompared"] = 1,
            ["nativeOwnerDisposed"] = true, ["rootMapperGroups"] = groups.Count,
            ["heapSnapshotLoaded"] = false, ["crawlerFlags"] = CrawlerOptions(),
            ["source"] = SessionState.GetString(Key + "source", "") };
    }

    private static void Request(string id, string evidence = Evidence)
    {
        Prepare();
        Require(!File.Exists(Path.Combine(Output, "memory-analysis-result.json")), "Analysis output is create-only.");
        Write("memory-analysis-interop.json", Interop().ToString());
        SessionState.SetBool(Key + "pending", true);
        journal = Writer("memory-analysis-progress.jsonl");
        work = Analyze(id, evidence);
    }
    private static void Pump()
    {
        if (!SessionState.GetBool(Key + "pending", false) || finishing) return;
        try
        {
            Require(EditorApplication.timeSinceStartup - double.Parse(SessionState.GetString(Key + "started", "0"), CultureInfo.InvariantCulture) < 600,
                "Snapshot analysis exceeded its600-second owned window.");
            Require(!SessionState.GetBool(Key + "failed", false), "Console error during snapshot analysis.");
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (!work.MoveNext()) Finish(true, null);
        }
        catch (Exception error) { Debug.LogException(error); Finish(false, error); }
    }

    private static IEnumerator Analyze(string id, string evidence)
    {
        JObject proof = JObject.Parse(File.ReadAllText(evidence));
        string snapshotSource = (string)proof["source_digest"] ?? (string)proof["source"];
        Require(evidence == Evidence || snapshotSource == SessionState.GetString(Key + "source", ""),
            "Post-optimization captures must match the current frozen source.");
        JObject record = proof["snapshots"] is JArray records
            ? records.OfType<JObject>().Single(value => (string)value["id"] == id)
            : proof;
        string path = Path.GetFullPath((string)record["path"]);
        Require(new FileInfo(path).Length == (long)record["bytes"], "Input snapshot length changed.");
        var hashTask = Task.Run(() => Hash(path));
        while (!hashTask.IsCompleted) yield return null;
        Require(hashTask.GetAwaiter().GetResult() == (string)record["sha256"], "Input snapshot hash changed.");
        Progress("input-hash-verified", new JObject { ["id"] = id, ["bytes"] = (long)record["bytes"] });
        Type readerType = Package.GetType("Unity.MemoryProfiler.Editor.Format.QueriedSnapshot.FileReader", true);
        reader = Activator.CreateInstance(readerType, true);
        Require(readerType.GetMethod("Open", Instance).Invoke(reader, new object[] { path }).ToString() == "Success",
            "Official snapshot reader did not open the input.");
        Type snapshotType = Package.GetType("Unity.MemoryProfiler.Editor.CachedSnapshot", true);
        snapshot = snapshotType.GetConstructors(Instance).Single(value => value.GetParameters().Length == 2)
            .Invoke(new[] { reader, (object)true });
        JObject flags = CrawlerOptions();
        Progress("official-load-complete", new JObject { ["crawlerFlags"] = flags });
        var processing = (IEnumerator)snapshotType.GetMethod("PostProcess", Instance).Invoke(snapshot, new object[] { true });
        try
        {
            while (processing.MoveNext())
            {
                object status = processing.Current;
                Progress("official-post-process", new JObject { ["step"] = Long(Read(status, "CurrentStep")),
                    ["steps"] = Long(Read(status, "StepCount")), ["status"] = (string)Read(status, "StepStatus") });
                yield return null;
            }
        }
        finally { (processing as IDisposable)?.Dispose(); }
        object data = Read(snapshot, "CrawledData"), roots = Read(snapshot, "RootAndImpactInfo");
        Require((bool)Read(snapshot, "Valid") && (bool)Read(data, "Crawled") && (bool)Read(roots, "SuccessfullyBuilt"),
            "Official crawl or root/Impact processing is incomplete.");
        object objectRows = Read(data, "m_ManagedObjects");
        string[] names = (string[])Read(Read(snapshot, "TypeDescriptions"), "TypeDescriptionName");
        string[] assemblies = (string[])Read(Read(snapshot, "TypeDescriptions"), "Assembly");
        var totals = new Dictionary<int, Aggregate>(); var seen = new HashSet<ulong>();
        bool definitionRetention = evidence == DefinitionValidationEvidence;
        var retentionObjects = definitionRetention ? new Dictionary<long, ObjectRow>() : null;
        var retentionEdges = definitionRetention ? new Dictionary<long, List<long>>() : null;
        long definitionArray = -1;
        var largest = new List<ObjectRow>(); var canaries = new HashSet<long>();
        long rawCount = 0, rawBytes = 0, uniqueBytes = 0, duplicateRows = 0, zeroAddressRows = 0;
        using (var writer = Writer("managed-objects.tsv"))
        {
            writer.WriteLine("row_index\tmanaged_object_index\taddress\ttype_index\tshallow_size\tunique_address");
            foreach (object value in Enumerate(objectRows))
            {
                var row = new ObjectRow { Index = rawCount, Canonical = Long(Read(value, "ManagedObjectIndex")),
                    Address = Convert.ToUInt64(Read(value, "PtrObject")), Type = Convert.ToInt32(Read(value, "ITypeDescription")),
                    Size = Long(Read(value, "Size")) };
                Require(row.Size >= 0, "Crawler returned a negative object size.");
                rawBytes = checked(rawBytes + row.Size);
                if (definitionRetention) retentionObjects.Add(row.Index, row);
                bool unique = row.Address != 0 && seen.Add(row.Address);
                if (row.Address == 0) zeroAddressRows++; else if (!unique) duplicateRows++;
                writer.WriteLine(string.Join("\t", rawCount, row.Canonical, row.Address.ToString("X"), row.Type, row.Size, unique));
                if (unique)
                {
                    uniqueBytes = checked(uniqueBytes + row.Size);
                    if (!totals.TryGetValue(row.Type, out Aggregate aggregate)) totals.Add(row.Type, aggregate = new());
                    aggregate.Count++; aggregate.Bytes = checked(aggregate.Bytes + row.Size);
                    if (largest.Count < 64 || row.Size > largest[largest.Count - 1].Size)
                    { largest.Add(row); largest.Sort((a, b) => b.Size.CompareTo(a.Size)); if (largest.Count > 64) largest.RemoveAt(64); }
                    if (row.Type >= 0 && names[row.Type] == "ManagedMemoryAuditBatch.ManagedMemoryAuditCanary")
                    { canaries.Add(row.Index); canaries.Add(row.Canonical); }
                }
                rawCount++;
                if ((rawCount & 8191) == 0) { Progress("managed-objects", new JObject { ["rows"] = rawCount }); yield return null; }
            }
        }
        Require(rawCount == Long(Read(objectRows, "Count")) && (ulong)rawBytes == Convert.ToUInt64(Read(data, "ManagedObjectMemoryUsage")),
            "Adapter object count/size sum differs from official crawler accounting.");
        Require(canaries.Count > 0 && totals.Where(pair => pair.Key >= 0 && names[pair.Key] == "ManagedMemoryAuditBatch.ManagedMemoryAuditCanary")
            .Sum(pair => pair.Value.Count) == 1, "Expected one reachable canary instance.");
        var selected = new HashSet<long>(largest.SelectMany(value => new[] { value.Index, value.Canonical }).Concat(canaries));
        string[] fieldNames = (string[])Read(Read(snapshot, "FieldDescriptions"), "FieldDescriptionName");
        long connections = 0, selectedConnections = 0; bool staticCanaryEdge = false; long payload = -1;
        object connectionRows = Read(data, "Connections");
        using (var writer = Writer("selected-managed-connections.tsv"))
        {
            writer.WriteLine("from_kind\tfrom_index\tto_kind\tto_index\tfield_index\tfield_name\tarray_index");
            foreach (object value in ConnectionRows(connectionRows))
            {
                object from = Read(value, "IndexFrom"), to = Read(value, "IndexTo");
                string fk = Kind(from), tk = Kind(to); long fi = Long(Read(from, "Index")), ti = Long(Read(to, "Index"));
                int field = Convert.ToInt32(Read(value, "FieldFrom"));
                string name = field >= 0 && field < fieldNames.Length ? fieldNames[field] : "";
                bool canaryTo = tk == "ManagedObject" && canaries.Contains(ti);
                if (fk == "ManagedType" && canaryTo && names[fi] == "ManagedMemoryAuditBatch" && name == "retainedCanary") staticCanaryEdge = true;
                if (fk == "ManagedObject" && canaries.Contains(fi) && tk == "ManagedObject" && name == "Payload") payload = ti;
                if (definitionRetention && fk == "ManagedObject" && tk == "ManagedObject")
                {
                    if (!retentionEdges.TryGetValue(fi, out List<long> targets)) retentionEdges.Add(fi, targets = new());
                    targets.Add(ti);
                    if (canaries.Contains(fi) && name == "ValidationDefinitions") definitionArray = ti;
                }
                if ((fk == "ManagedObject" && selected.Contains(fi)) || (tk == "ManagedObject" && selected.Contains(ti)))
                {
                    writer.WriteLine(string.Join("\t", fk, fi, tk, ti, field, Cell(name), Long(Read(value, "ArrayIndexFrom")))); selectedConnections++;
                }
                connections++;
                if ((connections & 32767) == 0) { Progress("managed-connections", new JObject { ["rows"] = connections }); yield return null; }
            }
        }
        Require(connections == Long(Read(connectionRows, "Count")) && staticCanaryEdge && payload >= 0,
            "Official graph did not preserve the known static canary/Payload edges.");
        if (definitionRetention)
        {
            Require((int)record["definitionValidationCanaryCount"] == 64 && definitionArray >= 0,
                "Definition capture lost its known64-root canary edge.");
            Write("definition-cache-retention.json", DefinitionRetention(retentionObjects, retentionEdges, names, definitionArray).ToString());
        }
        var buckets = new Dictionary<string, RootBucket>(StringComparer.Ordinal);
        Dictionary<long, string> groups = RootGroups(); seen.Clear();
        long groupIndex = 0, forestRows = 0, managedForestRows = 0, rootedBytes = 0;
        bool payloadVerified = false; string canaryRoot = null, payloadRoot = null;
        using (var writer = Writer("shortest-root-forest.tsv"))
        {
            writer.WriteLine("kind\tindex\troot_kind\troot_index\tparent_kind\tparent_index\tdepth\tvalid");
            foreach (object group in Enumerate(Read(roots, "m_ShortestPathInfo")))
            {
                string kind = groups[groupIndex]; long index = 0;
                IEnumerator managed = kind == "ManagedObject" ? Enumerate(objectRows).GetEnumerator() : null;
                try
                {
                    foreach (object value in Enumerate(group))
                    {
                        object root = Read(value, "Root"), parent = Read(value, "Parent"); bool valid = (bool)Read(value, "Valid");
                        string rootKey = Kind(root) + ":" + Long(Read(root, "Index"));
                        writer.WriteLine(string.Join("\t", kind, index, Kind(root), Long(Read(root, "Index")),
                            Kind(parent), Long(Read(parent, "Index")), Long(Read(value, "Depth")), valid));
                        if (managed != null)
                        {
                            Require(managed.MoveNext(), "Root forest has more managed rows than the crawler.");
                            object row = managed.Current; ulong address = Convert.ToUInt64(Read(row, "PtrObject"));
                            long size = Long(Read(row, "Size")); int type = Convert.ToInt32(Read(row, "ITypeDescription"));
                            if (address != 0 && seen.Add(address))
                            {
                                if (!buckets.TryGetValue(rootKey, out RootBucket bucket)) buckets.Add(rootKey, bucket = new() { Source = root });
                                bucket.Count++; bucket.Bytes = checked(bucket.Bytes + size); rootedBytes = checked(rootedBytes + size);
                            }
                            if (canaries.Contains(index)) canaryRoot = rootKey;
                            if (index == payload)
                            {
                                Require(type >= 0 && names[type] == "System.Byte[]" && size == 65536 + (long)record["metadata"]["arrayHeaderSize"]
                                    && valid && Kind(parent) == "ManagedObject" && canaries.Contains(Long(Read(parent, "Index"))),
                                    "Known canary payload size or root parent changed.");
                                payloadVerified = true; payloadRoot = rootKey;
                            }
                            managedForestRows++;
                        }
                        index++; forestRows++;
                        if ((forestRows & 32767) == 0) { Progress("root-forest", new JObject { ["rows"] = forestRows }); yield return null; }
                    }
                    if (managed != null) Require(!managed.MoveNext(), "Root forest has fewer managed rows than the crawler.");
                }
                finally { (managed as IDisposable)?.Dispose(); }
                groupIndex++;
            }
        }
        Require(groupIndex == groups.Count && managedForestRows == rawCount && rootedBytes == uniqueBytes
            && payloadVerified && canaryRoot == payloadRoot, "Root partition accounting or canary root validation failed.");
        var typeJson = new JArray();
        using (var writer = Writer("managed-types.tsv"))
        {
            writer.WriteLine("type_index\tname\tassembly\tunique_objects\tshallow_bytes");
            foreach (var pair in totals.OrderByDescending(value => value.Value.Bytes).ThenBy(value => value.Key))
            {
                string name = pair.Key >= 0 ? names[pair.Key] : "<unknown type>";
                string assembly = pair.Key >= 0 ? assemblies[pair.Key] : "<unknown assembly>";
                writer.WriteLine(string.Join("\t", pair.Key, Cell(name), Cell(assembly), pair.Value.Count, pair.Value.Bytes));
                typeJson.Add(new JObject { ["typeIndex"] = pair.Key, ["name"] = name, ["assembly"] = assembly,
                    ["count"] = pair.Value.Count, ["shallowBytes"] = pair.Value.Bytes });
            }
        }
        var rootJson = new JArray();
        using (var writer = Writer("managed-root-partitions.tsv"))
        {
            writer.WriteLine("root\tname\tunique_objects\tmanaged_shallow_bytes_not_dominator_retained");
            foreach (var pair in buckets.OrderByDescending(value => value.Value.Bytes).ThenBy(value => value.Key, StringComparer.Ordinal))
            {
                string name = (string)pair.Value.Source.GetType().GetMethod("GetName", Instance).Invoke(pair.Value.Source, new[] { snapshot });
                writer.WriteLine(string.Join("\t", pair.Key, Cell(name), pair.Value.Count, pair.Value.Bytes));
                rootJson.Add(new JObject { ["root"] = pair.Key, ["name"] = name, ["count"] = pair.Value.Count,
                    ["managedShallowBytes"] = pair.Value.Bytes });
            }
        }
        JObject heaps = HeapSections();
        Write("memory-analysis-summary.json", new JObject { ["id"] = id, ["source"] = SessionState.GetString(Key + "source", ""),
            ["snapshotSource"] = snapshotSource, ["snapshotSha256"] = (string)record["sha256"],
            ["package"] = "1.2.0", ["crawlerFlags"] = flags, ["officialValid"] = true, ["officialCrawled"] = true,
            ["officialRootInfoBuilt"] = true, ["rawManagedRows"] = rawCount, ["rawManagedBytes"] = rawBytes,
            ["uniqueAddressManagedBytes"] = uniqueBytes, ["duplicateAddressRows"] = duplicateRows,
            ["zeroAddressRows"] = zeroAddressRows, ["connectionRowsScanned"] = connections,
            ["selectedConnectionRows"] = selectedConnections, ["selectedConnectionScope"] = "All edges touching64largest objects or canary; other edges counted, not exported.",
            ["rootForestRows"] = forestRows, ["canaryStaticEdgeVerified"] = staticCanaryEdge,
            ["canaryPayloadSizeAndRootVerified"] = payloadVerified, ["heapSections"] = heaps,
            ["managedTypes"] = typeJson, ["managedRootShallowPartitions"] = rootJson,
            ["rootPartitionIsDominatorRetainedOrPackageImpact"] = false,
            ["analysisOwnership"] = "One snapshot owner; borrowed container copies never disposed separately. Snapshot and reader disposed by Finish.",
            ["runtimeFpsOrGameLeakProven"] = false }.ToString());
        Progress("analysis-export-complete", new JObject { ["objects"] = rawCount, ["uniqueBytes"] = uniqueBytes });
    }

    private static JObject DefinitionRetention(Dictionary<long, ObjectRow> objects,
        Dictionary<long, List<long>> edges, string[] names, long definitionArray)
    {
        HashSet<long> Reach(IEnumerable<long> seeds)
        {
            var visited = new HashSet<long>(); var queue = new Queue<long>(seeds);
            while (queue.Count > 0)
            {
                long index = queue.Dequeue(); if (!visited.Add(index)) continue;
                Require(objects.ContainsKey(index), "Official managed connection index is outside object rows: " + index);
                if (edges.TryGetValue(index, out List<long> children)) foreach (long child in children) queue.Enqueue(child);
            }
            return visited;
        }
        string Name(long index) { int type = objects[index].Type; return type >= 0 ? names[type] : "<unknown>"; }
        var canary = Reach(new[] { definitionArray });
        var formulas = canary.Where(index => Name(index) == "CharacterSkillCapabilityFormulaDefinition").ToArray();
        var roots = canary.Where(index => Name(index) == "CharacterSkillFormulaValidationSnapshot").ToArray();
        Require(formulas.Length == 64 && roots.Length == 64, "Official canary graph must contain64formulas and64cache slots.");
        var reachable = Reach(roots); var addresses = new HashSet<ulong>();
        var types = new Dictionary<string, Aggregate>(StringComparer.Ordinal);
        long ownBytes = 0, borrowedBytes = 0, ownCount = 0, borrowedCount = 0;
        foreach (long index in reachable)
        {
            ObjectRow row = objects[index];
            if (row.Address == 0 || !addresses.Add(row.Address)) continue;
            string name = Name(index);
            Require(!name.Contains("CharacterActor") && !name.Contains("Ledger") && !name.Contains("SaveData"),
                "Pure descriptor proof retained a game owner: " + name);
            bool borrowed = name == "System.String" || name.Contains("Comparer");
            if (borrowed) { borrowedCount++; borrowedBytes = checked(borrowedBytes + row.Size); }
            else { ownCount++; ownBytes = checked(ownBytes + row.Size); }
            if (!types.TryGetValue(name, out Aggregate total)) types.Add(name, total = new());
            total.Count++; total.Bytes = checked(total.Bytes + row.Size);
        }
        Require(ownBytes > 0 && ownCount >= 64 && roots.All(index => objects[index].Size > 0), "Official retained proof has no positive owned-object sizes.");
        return new JObject { ["status"] = "PASS_DEFINITION_CACHE_RETAINED_OBJECT_GRAPH", ["package"] = "1.2.0",
            ["formulas"] = formulas.Length, ["cache_slots"] = roots.Length,
            ["cache_slot_shallow_bytes"] = roots.Sum(index => objects[index].Size),
            ["cache_owned_reachable_objects"] = ownCount, ["cache_owned_reachable_shallow_bytes"] = ownBytes,
            ["borrowed_string_comparer_objects"] = borrowedCount, ["borrowed_string_comparer_shallow_bytes"] = borrowedBytes,
            ["types"] = new JArray(types.OrderByDescending(pair => pair.Value.Bytes).Select(pair => new JObject {
                ["name"] = pair.Key, ["objects"] = pair.Value.Count, ["shallow_bytes"] = pair.Value.Bytes })),
            ["source"] = SessionState.GetString(Key + "source", ""),
            ["scope"] = "Official object/connection crawl from64cache roots in prepared canary. Union by unique address; copied descriptor/snapshot graph measured separately from borrowed strings/comparers. Scenario-specific added managed objects, not dominator-retained/OS RAM or a process-wide GC delta." };
    }

    private static JObject HeapSections()
    {
        object cache = Read(snapshot, "ManagedHeapSections");
        IEnumerator sizes = Enumerate(Read(cache, "SectionSize")).GetEnumerator();
        var totals = new Dictionary<string, Aggregate>(StringComparer.Ordinal); long count = 0;
        try
        {
            foreach (object type in Enumerate(Read(cache, "SectionType")))
            {
                Require(sizes.MoveNext(), "Heap section size/type counts differ."); string name = type.ToString();
                if (!totals.TryGetValue(name, out Aggregate value)) totals.Add(name, value = new());
                value.Count++; value.Bytes = checked(value.Bytes + checked((long)Convert.ToUInt64(sizes.Current))); count++;
            }
            Require(!sizes.MoveNext() && count == Long(Read(cache, "Count")), "Heap section count differs.");
        }
        finally { (sizes as IDisposable)?.Dispose(); }
        return new JObject(totals.Select(value => new JProperty(value.Key, new JObject { ["count"] = value.Value.Count,
            ["reservedSectionBytes"] = value.Value.Bytes })));
    }

    private static Dictionary<long, string> RootGroups()
    {
        Type mapper = Package.GetType("Unity.MemoryProfiler.Editor.SourceIndexToRootAndImpactInfoMapper", true);
        var map = new Dictionary<long, string>();
        string[] names = { "NativeRootReferences", "Scenes", "Prefabs", "NativeObjects", "NativeAllocations", "ManagedTypes", "GCHandles", "MangedObjects", "ManagedRoots", "ManagedHeapSections" };
        string[] kinds = { "NativeRootReference", "Scene", "Prefab", "NativeObject", "NativeAllocation", "ManagedType", "GCHandleIndex", "ManagedObject", "ManagedRoot", "ManagedHeapSection" };
        for (int i = 0; i < names.Length; i++) map.Add(Long(mapper.GetField("IndexInNestedArrayFor" + names[i], BindingFlags.Public | BindingFlags.Static).GetRawConstantValue()), kinds[i]);
        return map;
    }
    private static JObject CrawlerOptions()
    {
        Type features = Package.GetType("Unity.MemoryProfiler.Editor.MemoryProfilerSettings+FeatureFlags", true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        object options = features.GetProperty("ConfigurableCrawlerOptions", flags).GetValue(null);
        return new JObject {
            ["potentialPointersToNativeAllocations"] = (bool)Read(options, "ManagedCrawlerConsidersPotentialPointersToNativeAllocations"),
            ["potentialPointersOutsideEntitiesNamespace"] = (bool)Read(options, "ManagedCrawlerConsidersPotentialPointersToNativeAllocationsOutsideOfEntitiesNamespace"),
            ["pointersToGcHandleHeldObjects"] = (bool)features.GetField("ManagedCrawlerConsidersPointersToGCHandleHeldManagedObjects", flags).GetValue(null),
            ["generateRootsAndImpact"] = (bool)features.GetProperty("GenerateDataForRootsAndImpact_2025_11", flags).GetValue(null)
        };
    }
    private static IEnumerable ConnectionRows(object blocks)
    {
        long remaining = Long(Read(blocks, "Count"));
        foreach (Array block in Enumerate(Read(blocks, "m_Blocks")))
            for (int i = 0; i < block.Length && remaining > 0; i++, remaining--) yield return block.GetValue(i);
        Require(remaining == 0, "Connection blocks do not cover valid Count.");
    }
    private static IEnumerable Enumerate(object value) => value as IEnumerable
        ?? throw new InvalidOperationException("Pinned package container does not implement IEnumerable: " + value?.GetType().FullName);
    private static object Read(object owner, string name)
    {
        Type type = owner.GetType();
        if (!Members.TryGetValue((type, name), out MemberInfo member))
        {
            member = (MemberInfo)type.GetField(name, Instance) ?? type.GetProperty(name, Instance);
            Require(member != null, "Pinned package member missing: " + type.FullName + "." + name);
            Members.Add((type, name), member);
        }
        return member is FieldInfo field ? field.GetValue(owner) : ((PropertyInfo)member).GetValue(owner);
    }
    private static long Long(object value) => Convert.ToInt64(value, CultureInfo.InvariantCulture);
    private static string Kind(object value) => Read(value, "Id").ToString();
    private static string Cell(string value) => (value ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
    private static string Hash(string path)
    {
        using var file = File.OpenRead(path); using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }
    private static void Progress(string phase, JObject detail)
    {
        detail["phase"] = phase; detail["editorSeconds"] = EditorApplication.timeSinceStartup;
        journal.WriteLine(detail.ToString(Newtonsoft.Json.Formatting.None)); journal.Flush();
    }
    private static void Observe(string text, string stack, LogType type)
    {
        if (SessionState.GetBool(Key + "pending", false)
            && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
        {
            SessionState.SetBool(Key + "failed", true);
            string old = SessionState.GetString(Key + "errors", "");
            if (old.Length < 65536) SessionState.SetString(Key + "errors", old + "\n" + text + "\n" + stack);
        }
    }
    private static void Finish(bool succeeded, Exception error)
    {
        if (finishing) return; finishing = true; string cleanupError = null;
        try { (work as IDisposable)?.Dispose(); }
        catch (Exception failure) { cleanupError = failure.ToString(); }
        try
        {
            if (snapshot != null) ((IDisposable)snapshot).Dispose();
            else if (reader != null) reader.GetType().GetMethod("Close", Instance).Invoke(reader, null);
        }
        catch (Exception failure) { cleanupError = (cleanupError ?? "") + "\n" + failure; }
        journal?.Dispose(); journal = null; snapshot = null; reader = null;
        bool passed = succeeded && cleanupError == null && !SessionState.GetBool(Key + "failed", false)
            && V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest() == SessionState.GetString(Key + "source", "");
        Write("memory-analysis-errors.txt", (error?.ToString() ?? "") + SessionState.GetString(Key + "errors", ""));
        Write("memory-analysis-result.json", new JObject { ["completed"] = passed,
            ["source"] = SessionState.GetString(Key + "source", ""), ["readerAndSnapshotDisposed"] = cleanupError == null,
            ["cleanupError"] = cleanupError, ["headless"] = true, ["modelDeferred"] = true,
            ["uiServiceCalled"] = false, ["packageCacheModified"] = false }.ToString());
        SessionState.SetBool(Key + "pending", false); EditorApplication.Exit(passed ? 0 : 1);
    }
    private static StreamWriter Writer(string name)
    {
        Directory.CreateDirectory(Output); return new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew));
    }
    private static void Write(string name, string value) { using var writer = Writer(name); writer.Write(value); }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
