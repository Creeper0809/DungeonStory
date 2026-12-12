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
using UnityEngine;
using VContainer;

internal static class ResearchArchiveOptimizationVerifier
{
    internal const string Prefix = "Audit.ResearchArchive.";
    internal static readonly string[] Names = { Prefix + "Warm.Before", Prefix + "Warm.After", Prefix + "Cold.Before", Prefix + "Cold.After", Prefix + "Actual.Before", Prefix + "Actual.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(n => new ProfilerMarker(n)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private static long consumed;
    private delegate bool AssignmentLookup(ResearchProjectSO project, string destination, out bool reserved);
    private static readonly FieldInfo ReadField = typeof(WorldItemQueryService).GetField("deliveryAssignmentRead", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static JObject VerifyControlled()
    {
        int comparisons = 0, errors = 0;
        var values = new[] { null, "", "a", "A", "a|b", "한글", "İ" };
        var rows = new List<WorldItemStackSnapshot> { null };
        foreach (string item in values) foreach (string dest in values) foreach (int quantity in new[] { -1, 0, 1, 5 })
            rows.Add(new() { ItemId = item, DestinationId = dest, Quantity = quantity, ReservedQuantity = quantity % 3, State = rows.Count % 2 == 0 ? WorldItemStackState.FacilityBuffer : WorldItemStackState.Loose, Position = new(rows.Count, -rows.Count) });
        rows.Add(new() { ItemId = "a", DestinationId = "a", Quantity = 2, ReservedQuantity = -1 });
        var direct = new WorldItemDeliveryAssignmentRead(rows);
        foreach (string item in values) foreach (string dest in values)
        { Require(FullReadView(rows, item, dest) == FullReadView(direct, item, dest), "Direct key/quantity/reservation/archive/position aggregation differed."); comparisons++; }

        using (var f = Fixture.Prepared(128))
        {
            CompareQuery(f); CompareQuery(f);
            var held = f.Query.GetDeliveryAssignments(); string old = Assignment(held, "research-blueprint:101", Fixture.Destination);
            Require(ReferenceEquals(held, f.Query.GetDeliveryAssignments()), "Same cache did not share its immutable read.");
            var copy = f.Query.GetAllStacks(); copy[0].ReservedQuantity = 9999; copy[0].Components[0].values.Clear();
            Require(old == Assignment(f.Query.GetDeliveryAssignments(), "research-blueprint:101", Fixture.Destination), "Public mutation leaked into index.");
            foreach (WorldItemStackState state in Enum.GetValues(typeof(WorldItemStackState))) foreach (int quantity in new[] { -1, 0, 1, 5 }) foreach (int reserved in new[] { -1, 0, 1, 9 })
            {
                f.Repository.Records[0].state = state; f.Repository.Records[0].quantity = quantity; f.Repository.Records[0].reservedQuantity = reserved;
                f.Repository.MarkChanged(); CompareQuery(f);
            }
            Require(old == Assignment(held, "research-blueprint:101", Fixture.Destination), "Previously returned immutable read changed.");
            var prior = f.Query.GetDeliveryAssignments(); f.Repository.MarkChanged(); f.Query.GetAllStacks();
            Require(ReadField.GetValue(f.Query) == null, "An unrelated public cache rebuild retained a stale index.");
            Require(!ReferenceEquals(prior, f.Query.GetDeliveryAssignments()), "Rebuilt cache reused the old index.");
            foreach (bool mass in new[] { false, true })
            {
                f.Error = new InvalidOperationException("qa:unrelated-archive-" + mass); f.MassError = mass; f.ErrorItem = f.Repository.Records.Last().itemId;
                f.Repository.MarkChanged(); CompareQuery(f); f.ErrorItem = null; CompareQuery(f);
            }
            RootBoundary(f.Roots, "BeginRestoreStaging");
            var candidate = new WorldItemRepositoryState { ItemStackVersion = f.Repository.ItemStackVersion + 1 }; candidate.Records.Add(Record(900, "research-blueprint:101", "candidate", 2, 1));
            f.Roots.Replace(candidate); CompareQuery(f); RootBoundary(f.Roots, "DiscardRestoreStaging"); CompareQuery(f);
            RootBoundary(f.Roots, "BeginRestoreStaging"); candidate = new() { ItemStackVersion = f.Repository.ItemStackVersion + 2 }; candidate.Records.Add(Record(901, "research-blueprint:101", Fixture.Destination, 1, 0));
            f.Roots.Replace(candidate); CompareQuery(f); RootBoundary(f.Roots, "PublishRestoreStaging"); CompareQuery(f);
            Require(ReferenceEquals(candidate.Records, f.Repository.Records), "Restore publication lost candidate rows.");
        }
        string[] cases = { "assigned", "reserved", "committed", "missing", "failed-request", "false-positive-quantity", "archived", "unavailable", "null-items", "duplicate-project", "midpass-reservation", "public-rebuild", "cold-blueprint-change", "null-blueprint", "commit-fault", "request-fault", "reconcile-fault" };
        foreach (string name in cases) foreach (bool legacy in new[] { false, true })
        {
            using var a = Fixture.Prepared(24, 2, legacy); using var b = Fixture.Prepared(24, 2, legacy);
            a.Configure(name); b.Configure(name);
            string expected = Capture(a.Before), actual = Capture(b.After);
            Require(expected == actual && a.TraceView() == b.TraceView() && a.Owner() == b.Owner(), "Archive pass/command/short-circuit/failure differed: " + name + "/" + legacy + "\n" + expected + "\n" + actual + "\n" + a.TraceView() + "\n" + b.TraceView());
            comparisons++; if (expected.StartsWith("error:")) errors++;
        }
        int statusChecks = VerifyStatusMatrix(); comparisons += statusChecks;
        using var memory = Fixture.Prepared(128); memory.Query.GetDeliveryAssignments();
        var result = new JObject { ["status"] = "PASS_RESEARCH_ARCHIVE_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = errors,
            ["direct_key_comparisons"] = 49, ["consumer_cases"] = cases.Length, ["legacy_consumer_cases"] = cases.Length,
            ["full_cache_validation_and_failure_order"] = true, ["immutable_read_and_public_clone_isolation"] = true,
            ["rebuild_clears_derived_read"] = true, ["restore_staging_discard_publish"] = true,
            ["command_reservation_short_circuit_wake_trace_equal"] = true, ["physical_item_getter_after_cache_capture"] = true,
            ["status_comparisons"] = statusChecks, ["full_public_status_and_lookup_order_equal"] = true,
            ["index_structure"] = IndexStructure(memory.Query.GetDeliveryAssignments()), ["tail_cpu"] = TailCpu(), ["allocationMeasured"] = false };
        return result;
        void CompareQuery(Fixture f)
        {
            string owner = f.Owner(); f.Trace.Clear(); string expected = Capture(() => QueryView(f, false)); string trace = f.TraceView();
            f.Trace.Clear(); string actual = Capture(() => QueryView(f, true));
            Require(expected == actual && trace == f.TraceView() && owner == f.Owner(), "Index query output/cold authority order/owner differed.");
            comparisons++; if (expected.StartsWith("error:")) errors++;
        }
    }

    internal static JObject VerifyActual(IObjectResolver services)
    {
        var runtime = services.Resolve<ProgressionSceneRuntimeReferences>().BlueprintResearch;
        Require(runtime != null, "Actual research runtime missing.");
        var items = (IWorldItemStackRuntime)Field(runtime, "itemStackRuntime"); var physical = items as WorldItemStackRuntime;
        Require(physical != null && items is IWorldItemDeliveryAssignmentQuery, "Actual owner lacks assignment read.");
        var coordinator = (BlueprintResearchProjectCoordinator)Field(runtime, "projectCoordinator");
        string owner = JsonConvert.SerializeObject(physical.Capture()), state = JsonUtility.ToJson(runtime.State); int checks = 0;
        var lookup = Lookup(runtime); var status = coordinator.BlueprintArchiveQuery as ResearchBlueprintArchiveQuery;
        Require(status != null, "Actual archive status provider changed."); var oldStatus = OriginalStatus(status); int statusChecks = 0;
        foreach (var project in coordinator.ProjectCatalog.Projects.Where(p => p?.Blueprint != null))
        {
            Require(StatusView(oldStatus.GetStatus(project.Blueprint)) == StatusView(status.GetStatus(project.Blueprint)), "Actual full public archive status differed."); statusChecks++;
            foreach (string destination in new[] { "", "qa:missing", ResearchBlueprintArchiveDestinationAuthority.BuildDestinationId("qa:missing") })
            { Require(OldAssignment(items, project, destination) == NewAssignment(lookup, project, destination), "Actual assignment differed."); checks++; }
            if (coordinator.BlueprintArchiveQuery.TryGetPreferredArchive(project.Blueprint, out _, out string preferred))
            { Require(OldAssignment(items, project, preferred) == NewAssignment(lookup, project, preferred), "Actual preferred archive assignment differed."); checks++; }
        }
        Require(checks > 0 && owner == JsonConvert.SerializeObject(physical.Capture()) && state == JsonUtility.ToJson(runtime.State), "Actual read changed physical/research owner.");
        // Existing production archive claim restore/rollback fixture, without running unrelated research scenarios.
        var restore = typeof(ResearchTreeDebugScenarios).GetMethod("VerifyResearchArchiveDestinationClaimRestoreAndRollback", BindingFlags.Static | BindingFlags.NonPublic);
        Require((bool)restore.Invoke(null, null), "Archive destination claim restore/rollback failed.");
        var result = VerifyControlled(); result["status"] = "PASS_RESEARCH_ARCHIVE_ACTUAL";
        result["actual_comparisons"] = checks; result["actual_owners_unchanged"] = true; result["archive_claim_restore_rollback"] = true;
        result["actual_status_comparisons"] = statusChecks; result["actual_full_public_status_equal"] = true;
        result["actual_index_structure"] = IndexStructure(((IWorldItemDeliveryAssignmentQuery)items).GetDeliveryAssignments());
        return result;
    }

    internal static Action CreateRawProbe(IObjectResolver services)
    {
        var runtime = services.Resolve<ProgressionSceneRuntimeReferences>().BlueprintResearch;
        var coordinator = (BlueprintResearchProjectCoordinator)Field(runtime, "projectCoordinator");
        var project = coordinator.ProjectCatalog.Projects.First(p => p?.Blueprint != null);
        var status = (ResearchBlueprintArchiveQuery)coordinator.BlueprintArchiveQuery; var oldStatus = OriginalStatus(status);
        bool reverse = false;
        return () => {
            Fixture warm; Fixture[][] cold;
            using (Setup.Auto())
            {
                warm = Fixture.Prepared(128, useStatus: true); warm.TraceEnabled = false; warm.Before(); warm.After(); Consume(oldStatus.GetStatus(project.Blueprint)); Consume(status.GetStatus(project.Blueprint));
                cold = Enumerable.Range(0, 2).Select(_ => Enumerable.Range(0, 5).Select(i => Fixture.Prepared(128, useStatus: true)).ToArray()).ToArray();
                foreach (var group in cold) foreach (var f in group) f.TraceEnabled = false;
            }
            try
            {
                for (int shape = 0; shape < 3; shape++)
                {
                    if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                    void Run(bool current)
                    {
                        using (Markers[shape * 2 + (current ? 1 : 0)].Auto()) for (int i = 0; i < 5; i++)
                        {
                            if (shape == 2) Consume(current ? status.GetStatus(project.Blueprint) : oldStatus.GetStatus(project.Blueprint));
                            else if (shape == 1) { if (current) cold[1][i].After(); else cold[0][i].Before(); }
                            else { if (current) warm.After(); else warm.Before(); }
                        }
                    }
                }
            }
            finally { using (Setup.Auto()) { warm.Dispose(); foreach (var group in cold) foreach (var f in group) f.Dispose(); } }
            reverse = !reverse;
        };
    }

    private static JArray TailCpu()
    {
        using var f = Fixture.Prepared(128, useStatus: true); f.TraceEnabled = false; var result = new JArray();
        for (int i = 0; i < 64; i++) { f.Before(); f.After(); }
        for (int pair = 0; pair < 512; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
            if (current) f.After(); else f.Before(); long elapsed = Stopwatch.GetTimestamp() - start;
            result.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "index" : "b59", ["calls"] = 1, ["projects_per_pass"] = 21,
                ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
        }
        return result;
    }

    private static JObject IndexStructure(WorldItemDeliveryAssignmentRead read)
    {
        var data = (IDictionary)typeof(WorldItemDeliveryAssignmentRead).GetField("assignments", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(read);
        var positions = (IDictionary)typeof(WorldItemDeliveryAssignmentRead).GetField("firstPositions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(read);
        Require(typeof(WorldItemDeliveryAssignmentRead).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Length == 2, "Read holds unexpected instance state.");
        foreach (DictionaryEntry row in data) Require(row.Key is ValueTuple<string, string> && row.Value is byte flags && flags <= 3, "Assignment index retains non-value metadata.");
        foreach (DictionaryEntry row in positions) Require(row.Key is ValueTuple<string> && row.Value is Vector2Int, "Position index retains non-value metadata.");
        var entries = data.GetType().GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic) ?? data.GetType().GetField("entries", BindingFlags.Instance | BindingFlags.NonPublic);
        return new JObject { ["entries"] = data.Count, ["slots"] = entries?.GetValue(data) is Array array ? array.Length : -1,
            ["first_position_entries"] = positions.Count, ["keys_strings_values_flags_and_positions_only"] = true, ["world_stack_or_component_references"] = 0, ["exact_retained_bytes_measured"] = false };
    }
    private static int VerifyStatusMatrix()
    {
        var worldType = typeof(ResearchTreeDebugScenarios).GetNestedType("ResearchArchiveRestoreWorld", BindingFlags.NonPublic);
        using var world = (IDisposable)worldType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
        var archive = (BuildableObject)worldType.GetProperty("Archive").GetValue(world); archive.gameObject.SetActive(true);
        using var f = Fixture.Prepared(4, 2); int checks = 0;
        foreach (bool present in new[] { false, true })
        {
            f.StatusBuildings.Clear(); if (present) f.StatusBuildings.Add(archive);
            Require(f.Status.GetValidArchives().Count == (present ? 1 : 0), "Controlled archive room was not eligible.");
            Compare(null);
            foreach (WorldItemStackState state in Enum.GetValues(typeof(WorldItemStackState))) foreach (string destination in new[] { Fixture.Destination, ResearchBlueprintArchiveQuery.GetDestinationId(archive) }) foreach (int quantity in new[] { -1, 0, 1, 5 })
            {
                foreach (var row in f.Repository.Records) row.quantity = 0;
                var first = f.Repository.Records[0]; first.quantity = quantity; first.destinationId = destination; first.state = state; first.position = new(7, -4);
                f.Repository.MarkChanged(); Compare(f.Projects[0].Blueprint);
            }
        }
        // First matching row position wins, even when a later row is reserved or carried.
        f.StatusBuildings.Clear(); foreach (var row in f.Repository.Records) row.quantity = 0;
        f.Repository.Records[0].quantity = 2; f.Repository.Records[0].position = new(-3, 19);
        f.Repository.Records[2].quantity = 1; f.Repository.Records[2].position = new(100, 20); f.Repository.Records[2].state = WorldItemStackState.Carried;
        f.Repository.MarkChanged(); Compare(f.Projects[0].Blueprint);
        foreach (bool mass in new[] { false, true })
        {
            f.Repository.Records.Last().quantity = 1; f.ErrorItem = f.Repository.Records.Last().itemId; f.Error = new InvalidOperationException("qa:status-unrelated-" + mass); f.MassError = mass;
            f.Repository.MarkChanged(); Compare(f.Projects[0].Blueprint); f.ErrorItem = null; Compare(f.Projects[0].Blueprint);
        }
        return checks;
        void Compare(FacilityBlueprintSO blueprint)
        {
            string owner = f.Owner(); f.Trace.Clear(); string expected = Capture(() => StatusView(f.OldStatus.GetStatus(blueprint))); string trace = f.TraceView();
            f.Trace.Clear(); string actual = Capture(() => StatusView(f.Status.GetStatus(blueprint)));
            Require(expected == actual && trace == f.TraceView() && owner == f.Owner(), "Full public archive status/value/lookup order changed.\n" + expected + "\n" + actual + "\n" + trace + "\n" + f.TraceView()); checks++;
        }
    }
    private static ArchiveStatusQueryB59Reference OriginalStatus(ResearchBlueprintArchiveQuery query) => new(
        (IBuildingWorldQuery)Field(query, "buildingWorld"), (ICharacterWorldQuery)Field(query, "characterWorld"), (IRoomLayoutCache)Field(query, "roomLayoutCache"),
        (IWorldItemStackRuntime)Field(query, "itemRuntime"), (IFacilityShopCatalog)Field(query, "facilityCatalog"), (IPhysicalItemMassQuery)Field(query, "massQuery"),
        (IFacilityBufferPhysicalOccupancyQuery)Field(query, "occupancy"), (IFacilityBufferMassCapacityQuery)Field(query, "capacities"));
    private static string StatusView(ResearchBlueprintArchiveStatus status) => JsonConvert.SerializeObject(new { status.IsArchived, status.IsInTransit, status.Location, status.Blocker });
    private static void Consume(ResearchBlueprintArchiveStatus status) { consumed += status.Location.Length + status.Blocker.Length + (status.IsArchived ? 2 : 0) + (status.IsInTransit ? 1 : 0); }
    private static string QueryView(Fixture f, bool current)
    {
        var rows = current ? null : f.Reference.GetAllStacks(); var read = current ? f.Query.GetDeliveryAssignments() : null;
        return string.Join("|", new[] { "research-blueprint:101", "research-blueprint:102", "qa:absent" }.SelectMany(item => new[] { Fixture.Destination, "", "candidate", "qa:absent" }.Select(dest => current ? FullReadView(read, item, dest) : FullReadView(rows, item, dest))));
    }
    private static string Assignment(IReadOnlyList<WorldItemStackSnapshot> rows, string item, string dest)
    { var assigned = rows.Where(s => s != null && s.Quantity > 0 && string.Equals(s.ItemId, item, StringComparison.Ordinal) && string.Equals(s.DestinationId, dest, StringComparison.Ordinal)).ToArray(); return (assigned.Length > 0) + "/" + assigned.Any(s => s.HasReservations); }
    private static string Assignment(WorldItemDeliveryAssignmentRead read, string item, string dest) => read.TryGetAssignment(item, dest, out bool reserved) + "/" + reserved;
    private static string FullReadView(IReadOnlyList<WorldItemStackSnapshot> rows, string item, string dest)
    {
        var first = rows.FirstOrDefault(s => s != null && s.Quantity > 0 && string.Equals(s.ItemId, item, StringComparison.Ordinal));
        bool archived = rows.Any(s => s != null && s.Quantity > 0 && string.Equals(s.ItemId, item, StringComparison.Ordinal) && string.Equals(s.DestinationId, dest, StringComparison.Ordinal) && s.State == WorldItemStackState.FacilityBuffer);
        return Assignment(rows, item, dest) + "/" + archived + "/" + (first == null ? "missing" : first.Position.x + "," + first.Position.y);
    }
    private static string FullReadView(WorldItemDeliveryAssignmentRead read, string item, string dest) => Assignment(read, item, dest) + "/" + read.HasArchivedStack(item, dest) + "/" + (read.TryGetFirstPosition(item, out var position) ? position.x + "," + position.y : "missing");
    private static string OldAssignment(IWorldItemStackRuntime items, ResearchProjectSO project, string dest)
    { var assigned = items.GetAllStacks().Where(s => s != null && s.Quantity > 0 && string.Equals(s.ItemId, project.Blueprint.PhysicalItemId, StringComparison.Ordinal) && string.Equals(s.DestinationId, dest, StringComparison.Ordinal)).ToArray(); return (assigned.Length > 0) + "/" + assigned.Any(s => s.HasReservations); }
    private static string NewAssignment(AssignmentLookup lookup, ResearchProjectSO project, string dest) => lookup(project, dest, out bool reserved) + "/" + reserved;
    private static AssignmentLookup Lookup(BlueprintResearchRuntime runtime) => (AssignmentLookup)typeof(BlueprintResearchRuntime).GetMethod("TryGetArchiveAssignment", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(AssignmentLookup), runtime);
    private static object Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    private static void Set(object owner, string name, object value) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
    private static void RootBoundary(DungeonRuntimeAggregateRootStore roots, string name) => typeof(DungeonRuntimeAggregateRootStore).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(roots, null);
    private static string Capture(Action action) { try { action(); return "ok"; } catch (Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return "error:" + error.GetType().FullName + "|" + error.Message; } }
    private static string Capture(Func<string> action) { try { return "value:" + action(); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + error.Message; } }
    private static WorldItemStackRecord Record(int index, string item, string destination, int quantity = 2, int reserved = 0) => new() { stackId = "qa:archive:" + index, itemInstanceId = "instance:" + index, itemId = item, destinationId = destination,
        quantity = quantity, reservedQuantity = reserved, state = WorldItemStackState.Stored, components = new() { new() { componentTypeId = "qa:archive:component", values = Enumerable.Range(0, 8).Select(i => new ItemStateValueSaveData { key = "field:" + i, kind = ItemStateValueKind.String, stringValue = new string('x', 48) }).ToList() } } };

    private sealed class Fixture : IDisposable
    {
        internal const string Destination = "qa:archive";
        internal readonly DungeonRuntimeAggregateRootStore Roots = new(); internal readonly WorldItemRepository Repository;
        internal readonly WorldItemQueryService Query; internal readonly ArchiveWorldQueryB59Reference Reference;
        internal readonly BlueprintResearchRuntime Runtime; internal readonly ResearchArchiveB59Reference Old;
        internal readonly ResearchBlueprintArchiveQuery Status; internal readonly ArchiveStatusQueryB59Reference OldStatus;
        internal readonly List<BuildableObject> StatusBuildings = new(); internal IReadOnlyList<ResearchProjectSO> Projects => projects;
        internal readonly List<string> Trace = new(); internal bool TraceEnabled = true, MassError; internal string ErrorItem; internal Exception Error;
        private readonly List<UnityEngine.Object> owned = new(); private readonly List<ResearchProjectSO> projects = new();
        private readonly IWorldItemStackRuntime items; private readonly Action actualPass;
        private string scenario; private int statusCalls; private bool faultSent, currentPass; private readonly bool legacy, useStatus;
        internal static Fixture Prepared(int count, int projectCount = 21, bool legacy = false, bool useStatus = false)
        { var f = new Fixture(projectCount, legacy, useStatus); for (int i = 0; i < count; i++) f.Repository.Records.Add(Record(i, "research-blueprint:" + (101 + i % projectCount), Destination)); return f; }
        private Fixture(int count, bool legacy, bool useStatus)
        {
            this.legacy = legacy; this.useStatus = useStatus;
            Repository = new(new GuidPersistentIdGenerator(), Roots); var catalog = new WorldCatalog(this); var mass = new Mass(this);
            Query = new(catalog, mass, Repository, EditorNullItemMarkerPresenter.Instance); Reference = new(catalog, mass, Repository, EditorNullItemMarkerPresenter.Instance);
            var go = Own(new GameObject("QA Research Archive")); go.SetActive(false); var archive = go.AddComponent<BuildableObject>(); Runtime = go.AddComponent<BlueprintResearchRuntime>();
            for (int i = 0; i < count; i++)
            { var blueprint = Own(ScriptableObject.CreateInstance<FacilityBlueprintSO>()); blueprint.id = 101 + i; var project = Own(ScriptableObject.CreateInstance<ResearchProjectSO>()); Set(project, "blueprint", blueprint); Set(project, "projectId", "qa:archive:" + i); projects.Add(project); }
            items = legacy ? Proxy<IWorldItemStackRuntime>(Items) : ValueProxy(Items);
            var buildingWorld = Proxy<IBuildingWorldQuery>((n, a) => { Log("buildings:" + n); return n == "get_Buildings" ? StatusBuildings : n == "get_BuildingVersion" ? 0 : throw new NotSupportedException(n); });
            var characters = Proxy<ICharacterWorldQuery>((n, a) => { Log("characters:" + n); return n == "get_Characters" ? Array.Empty<CharacterActor>() : throw new NotSupportedException(n); });
            var rooms = new RoomLayoutCache();
            var facilityCatalog = Proxy<IFacilityShopCatalog>((n, a) => n == "get_Blueprints" ? projects.Select(p => p.Blueprint).ToArray() : throw new NotSupportedException(n));
            var occupancy = Proxy<IFacilityBufferPhysicalOccupancyQuery>((n, a) => throw new NotSupportedException(n));
            var capacities = Proxy<IFacilityBufferMassCapacityQuery>((n, a) => throw new NotSupportedException(n));
            Status = new(buildingWorld, characters, rooms, items, facilityCatalog, mass, occupancy, capacities);
            OldStatus = new(buildingWorld, characters, rooms, Proxy<IWorldItemStackRuntime>(Items), facilityCatalog, mass, occupancy, capacities);
            var projectCatalog = Proxy<IResearchProjectCatalog>((name, args) => name == "get_Projects" ? projects : throw new NotSupportedException(name));
            var archives = Proxy<IResearchBlueprintArchiveQuery>((name, args) => {
                if (name == "GetValidArchives") { Log("valid-archives"); return Array.Empty<BuildableObject>(); }
                if (name == "GetStatus") { statusCalls++; Log("status:" + ((FacilityBlueprintSO)args[0])?.id); OnStatus(); return useStatus ? currentPass ? Status.GetStatus((FacilityBlueprintSO)args[0]) : OldStatus.GetStatus((FacilityBlueprintSO)args[0]) : new ResearchBlueprintArchiveStatus(scenario == "archived", false, "", ""); }
                if (name == "TryGetPreferredArchive") { Log("preferred:" + ((FacilityBlueprintSO)args[0])?.id); args[1] = archive; args[2] = Destination; return !useStatus && scenario != "unavailable"; }
                throw new NotSupportedException(name);
            });
            var workforce = Proxy<IWorkforceReplanService>((name, args) => { Log(name + ":" + string.Join(",", args.Select(v => v?.ToString()))); return null; });
            Set(Runtime, "itemStackRuntime", items); Set(Runtime, "projectCoordinator", new BlueprintResearchProjectCoordinator(projectCatalog, archives, Proxy<IResearchFacilityCapacityQuery>((n, a) => throw new NotSupportedException(n)))); Set(Runtime, "workforceReplanService", workforce);
            Set(Runtime, "facilityShopCatalog", Proxy<IFacilityShopCatalog>((n, a) => n == "get_Blueprints" ? Array.Empty<FacilityBlueprintSO>() : throw new NotSupportedException(n)));
            Set(Runtime, "archiveDestinationClaimQuery", Proxy<IFacilityBufferDestinationClaimQuery>((n, a) => { Log(n); if (scenario == "reconcile-fault") throw new InvalidOperationException("qa:reconcile"); return n == "CaptureClaims" ? Array.Empty<FacilityBufferDestinationClaim>() : throw new NotSupportedException(n); }));
            Set(Runtime, "archiveCapacityQuery", Proxy<IFacilityBufferMassCapacityQuery>((n, a) => { Log(n); return n == "CaptureProfiles" ? Array.Empty<FacilityBufferCapacityProfile>() : throw new NotSupportedException(n); }));
            Set(Runtime, "archiveDestinations", Proxy<IFacilityBufferDestinationLifecycleCommand>((n, a) => throw new NotSupportedException(n))); Set(Runtime, "archiveReleases", Proxy<IFacilityBufferDestinationReleaseService>((n, a) => throw new NotSupportedException(n))); Set(Runtime, "physicalMass", mass);
            var reconcile = (Action)typeof(BlueprintResearchRuntime).GetMethod("ReconcileArchiveDestinationClaims", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Action), Runtime);
            Old = new(items, projectCatalog, archives, workforce, reconcile); actualPass = (Action)typeof(BlueprintResearchRuntime).GetMethod("RequestBlueprintArchiveDeliveries", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Action), Runtime);
        }
        internal void Before() { currentPass = false; Old.Run(); } internal void After() { currentPass = true; actualPass(); }
        internal void Configure(string name)
        {
            scenario = name; Trace.Clear();
            if (name is "missing" or "failed-request" or "false-positive-quantity" or "duplicate-project" or "null-blueprint" or "request-fault") Repository.Records.Clear();
            if (name == "reserved") foreach (var r in Repository.Records) r.reservedQuantity = 1;
            if (name == "duplicate-project") Set(projects[1], "blueprint", projects[0].Blueprint);
            if (name == "null-items") { Set(Runtime, "itemStackRuntime", null); Set(Old, "itemStackRuntime", null); }
        }
        private object Items(string name, object[] args)
        {
            if (name == "GetAllStacks") return Reference.GetAllStacks();
            if (name == "GetDeliveryAssignments") return Query.GetDeliveryAssignments();
            if (name == "GetCommittedHaulDeliveryQuantity") { Log("committed:" + args[0] + ":" + args[1]); if (scenario is "commit-fault" or "reserved") throw new InvalidOperationException("qa:committed"); return scenario == "committed" ? 1 : 0; }
            if (name == "TryRequestItemDelivery")
            {
                Log("request:" + string.Join(",", args.Take(4))); if (scenario == "request-fault") throw new InvalidOperationException("qa:request");
                args[4] = scenario is "missing" or "duplicate-project" or "false-positive-quantity" ? 1 : 0; args[5] = "qa:request-result";
                if (scenario == "duplicate-project") { Repository.Records.Add(Record(8000, (string)args[0], (string)args[3])); Repository.MarkChanged(); }
                return scenario != "false-positive-quantity";
            }
            throw new NotSupportedException(name);
        }
        private void OnStatus()
        {
            if (scenario == "null-blueprint") Set(projects[statusCalls - 1], "blueprint", null);
            if (statusCalls == 2 && (scenario is "midpass-reservation" or "public-rebuild"))
            { foreach (var record in Repository.Records) record.reservedQuantity = 1; Repository.MarkChanged(); if (scenario == "public-rebuild") { if (currentPass && !legacy) Query.GetAllStacks(); else Reference.GetAllStacks(); } }
        }
        private T Own<T>(T value) where T : UnityEngine.Object { owned.Add(value); return value; }
        internal void Log(string message) { if (TraceEnabled) Trace.Add(message); }
        internal string TraceView() => string.Join("|", Trace);
        internal string Owner() => JsonConvert.SerializeObject(Repository.Records) + "/" + Repository.ItemStackVersion;
        public void Dispose() { for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) UnityEngine.Object.DestroyImmediate(owned[i]); }
        private sealed class WorldCatalog : IDungeonItemCatalogProvider
        {
            private readonly Fixture f; internal WorldCatalog(Fixture f) { this.f = f; } public IReadOnlyList<DungeonItemDefinition> All => Array.Empty<DungeonItemDefinition>();
            public DungeonItemDefinition GetDefinition(string id) { f.Log("world:" + id); if (id == f.ErrorItem && !f.MassError && f.Error != null) throw f.Error; if (f.scenario == "cold-blueprint-change" && !f.faultSent) { f.projects[0].Blueprint.id = 909; f.faultSent = true; } return new(id, id, "", StockCategory.General, 1, null, 1f, 75); }
            public bool TryGetDefinition(string id, out DungeonItemDefinition value) { value = GetDefinition(id); return true; }
        }
        private sealed class Mass : IPhysicalItemMassQuery
        {
            private readonly Fixture f; internal Mass(Fixture f) { this.f = f; } public long AuthorityRevision => 0;
            public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId id) { f.Log("mass:" + id.Value); if (id.Value == f.ErrorItem && f.MassError && f.Error != null) throw f.Error; return new(1000); }
            public PhysicalMassGrams GetPreparedStackUnitMass(PhysicalItemMassSubject s) => throw new NotSupportedException();
            public PhysicalMassGrams GetStackUnitMass(ItemDefinitionId id, PhysicalItemMassSubject s) => throw new NotSupportedException();
            public PhysicalMassGrams GetStackTotalMass(PhysicalItemLotSnapshot lot) => throw new NotSupportedException();
            public PhysicalMassGrams GetQuantityMass(ItemDefinitionId id, PhysicalItemMassSubject s, int quantity) => throw new NotSupportedException();
        }
    }
    private static T Proxy<T>(Func<string, object[], object> handler) where T : class
    { T value = DispatchProxy.Create<T, ResearchArchiveVerificationProxy>(); ((ResearchArchiveVerificationProxy)(object)value).Handler = handler; return value; }
    private static IWorldItemStackRuntime ValueProxy(Func<string, object[], object> handler)
    { var value = DispatchProxy.Create<IWorldItemStackRuntime, ResearchArchiveItemValueProxy>(); ((ResearchArchiveVerificationProxy)(object)value).Handler = handler; return value; }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}

public class ResearchArchiveVerificationProxy : DispatchProxy
{
    internal Func<string, object[], object> Handler;
    protected override object Invoke(MethodInfo targetMethod, object[] args) => Handler(targetMethod.Name, args);
}
public class ResearchArchiveItemValueProxy : ResearchArchiveVerificationProxy, IWorldItemDeliveryAssignmentQuery
{
    WorldItemDeliveryAssignmentRead IWorldItemDeliveryAssignmentQuery.GetDeliveryAssignments() => (WorldItemDeliveryAssignmentRead)Handler("GetDeliveryAssignments", Array.Empty<object>());
}
#endif
