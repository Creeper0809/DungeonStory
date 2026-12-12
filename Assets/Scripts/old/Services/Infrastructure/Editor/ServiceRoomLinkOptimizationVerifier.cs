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
using UnityEditor;
using UnityEngine;

internal static class ServiceRoomLinkOptimizationVerifier
{
    internal const string BeforeName = "Audit.ServiceLinks.Before", AfterName = "Audit.ServiceLinks.After";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName);
    private static readonly ProfilerMarker Setup = new("Audit.ServiceLinks.Setup");
    private static readonly FieldInfo Sequence = typeof(ServiceRoomLinkRuntime).GetField("gridCheck", BindingFlags.NonPublic | BindingFlags.Instance);
    private static int consumed;

    internal static JObject VerifyControlled()
    {
        int comparisons = 0, rejected = 0;
        using (var fixture = new Fixture(2, 4, true))
        {
            var before = new ServiceRoomLinkB52Reference(fixture.World, fixture.Rooms);
            var after = new ServiceRoomLinkRuntime(fixture.World, fixture.Rooms);
            void Check(string name)
            {
                Require(View(before, fixture.Parts) == View(after, fixture.Parts), "Service links changed: " + name);
                Require(before.Version == after.Version, "Service link invalidation changed: " + name);
                comparisons++;
            }
            Check("initial operational hub/support");
            Require(after.TryGetLinkForSupport(fixture.Parts[1], out _), "Controlled authored support did not link.");
            Check("stable");
            Sequence.SetValue(after, uint.MaxValue);
            int version = after.Version; Check("sequence rollover");
            Require(after.Version == version, "Rollover spuriously rebuilt links.");
            fixture.Parts[1].SetGrid(fixture.Grids[1]); Check("add grid without BuildingVersion");
            fixture.Parts[0].SetGrid(fixture.Grids[1]); Check("remove old grid without BuildingVersion");
            foreach (var part in fixture.Parts) part.SetGrid(fixture.Grids[2]);
            Check("same-count grid replacement without BuildingVersion");
            foreach (var part in fixture.Parts) part.SetGrid(fixture.Grids[1]);
            Check("same-count grid replacement back");
            fixture.Parts[0].SetGrid(null); Check("null grid without BuildingVersion");
            fixture.Parts[0].SetGrid(fixture.Grids[0]); Check("add grid without BuildingVersion");
            fixture.World.Values = new[] { fixture.Parts[0], null, fixture.Parts[1], fixture.Parts[1] }; Check("duplicate support and null building");
            fixture.Grids[1].SetAreaType(Vector2Int.zero, Enum.GetValues(typeof(GridCellAreaType)).Cast<GridCellAreaType>()
                .First(value => value != fixture.Grids[1].GetGridCell(Vector2Int.zero).AreaType));
            Check("grid structural revision");
            fixture.World.BuildingVersion++; Check("building revision");
            var original = fixture.World.Values;
            fixture.World.Values = new ThrowingBuildings(original);
            string expected = Capture(() => before.TryGetLinkForSupport(null, out _));
            string actual = Capture(() => after.TryGetLinkForSupport(null, out _));
            Require(expected == actual && actual.StartsWith("error:"), "Enumeration failure was hidden or changed."); rejected++;
            fixture.World.Values = original; Check("retry after partial failed scan");
            fixture.World.Values = new[] { fixture.Parts[1], fixture.Parts[0] }; Check("reordered membership");
            fixture.World.Values = Array.Empty<BuildableObject>(); Check("empty world");
            fixture.World.Values = null; Check("null world list");
            fixture.World.Values = original; Check("membership restored without revision");
            fixture.World.BuildingVersion = int.MinValue; Check("revision minimum");
            fixture.World.BuildingVersion = int.MaxValue; Check("revision maximum");
        }
        var cpu = new JArray();
        foreach (int count in new[] { 0, 1, 32, 256 })
        {
            using var fixture = new Fixture(count, count > 1 ? 8 : 1, false);
            var before = new ServiceRoomLinkB52Reference(fixture.World, fixture.Rooms);
            var after = new ServiceRoomLinkRuntime(fixture.World, fixture.Rooms);
            before.TryGetLinkForSupport(null, out _); after.TryGetLinkForSupport(null, out _);
            for (int i = 0; i < 16; i++) { before.TryGetLinkForSupport(null, out _); after.TryGetLinkForSupport(null, out _); }
            for (int pair = 0; pair < 8; pair++)
            {
                if ((pair & 1) == 0) { Measure(false); Measure(true); } else { Measure(true); Measure(false); }
                void Measure(bool optimized)
                {
                    int gc = GC.CollectionCount(0); var watch = Stopwatch.StartNew();
                    for (int call = 0; call < 256; call++)
                    { if (optimized) after.TryGetLinkForSupport(null, out _); else before.TryGetLinkForSupport(null, out _); consumed++; }
                    watch.Stop(); cpu.Add(new JObject { ["buildings"] = count, ["grids"] = Math.Min(count, fixture.Grids.Length),
                        ["pair"] = pair, ["variant"] = optimized ? "reuse" : "b52", ["calls"] = 256,
                        ["ms"] = watch.Elapsed.TotalMilliseconds, ["gen0"] = GC.CollectionCount(0) - gc });
                }
            }
        }
        // Existing real service command fixture verifies missing-feature rejection,
        // saved blocked session, restored repair and exactly-once payment.
        ServiceSessionOutcomeDebugScenarios.RunR19ProcessFeatureContracts();
        return new JObject { ["status"] = "PASS_SERVICE_LINK_GRID_CHECK_CONTROLLED", ["state_comparisons"] = comparisons,
            ["matched_scan_failures"] = rejected, ["operational_link_verified"] = true, ["rollover_without_rebuild"] = true,
            ["service_feature_save_restore_repair_once"] = true, ["cpu"] = cpu, ["allocationMeasured"] = false,
            ["scope"] = "Frozen complete B52 runtime; full building scan retained, same membership/structural invalidation and original nearest-support rebuild. Existing dictionary gains uint visitation metadata; no extra grid collection. Controlled CPU excludes fixture preparation and does not measure global FPS." };
    }

    internal static JObject VerifyActual(IBuildingWorldQuery world, IRoomLayoutCache rooms, IServiceRoomLinkRuntime live)
    {
        var reference = new ServiceRoomLinkB52Reference(world, rooms);
        var parts = (world.Buildings ?? Array.Empty<BuildableObject>()).ToArray();
        string expected = View(reference, parts), actual = View(live, parts);
        Require(expected == actual, "Current scene links/features differ from frozen B52.");
        var result = VerifyControlled(); result["status"] = "PASS_SERVICE_LINK_GRID_CHECK_ACTUAL";
        result["actual_buildings"] = parts.Length; result["actual_link_count"] = parts.Count(p => reference.TryGetLinkForSupport(p, out _));
        result["actual_scene_queries_equal"] = true;
        result["actual_scope"] = "Read-only current scene query comparison plus authored controlled operational link and service rejection/save/repair contracts; no claim about natural call frequency or scene-wide performance.";
        return result;
    }

    internal static Action CreateRawProbe()
    {
        bool reverse = false;
        return () =>
        {
            Fixture fixture; ServiceRoomLinkB52Reference before; ServiceRoomLinkRuntime after;
            using (Setup.Auto())
            {
                fixture = new Fixture(256, 8, false);
                before = new ServiceRoomLinkB52Reference(fixture.World, fixture.Rooms);
                after = new ServiceRoomLinkRuntime(fixture.World, fixture.Rooms);
                before.TryGetLinkForSupport(null, out _); after.TryGetLinkForSupport(null, out _);
            }
            try
            {
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool optimized)
                {
                    using ((optimized ? After : Before).Auto())
                        for (int i = 0; i < 5; i++)
                        { if (optimized) after.TryGetLinkForSupport(null, out _); else before.TryGetLinkForSupport(null, out _); consumed++; }
                }
            }
            finally { using (Setup.Auto()) fixture.Dispose(); }
            reverse = !reverse;
        };
    }

    private static string View(IServiceRoomLinkRuntime runtime, IEnumerable<BuildableObject> parts)
    {
        var rows = new JArray();
        foreach (var part in parts.Where(p => p != null).Distinct())
        {
            var links = runtime.GetLinks(part);
            rows.Add(new JObject { ["part"] = part.GetInstanceID(), ["links"] = new JArray(links.Select(Link)) });
            bool found = runtime.TryGetLinkForSupport(part, out var support);
            rows.Add(new JObject { ["found"] = found, ["support"] = found ? Link(support) : null });
            foreach (var link in links)
                foreach (string tag in link.FeatureTags)
                {
                    bool resolved = runtime.TryResolveFeature(part, tag, out var building, out var ability);
                    rows.Add(new JObject { ["tag"] = tag, ["resolved"] = resolved, ["building"] = building == null ? 0 : building.GetInstanceID(),
                        ["ability"] = ability?.SupportId, ["has"] = runtime.HasFeatures(part, new[] { tag }, out var failure), ["failure"] = failure.Code.ToString() });
                }
        }
        runtime.TryGetLinkForSupport(null, out _);
        return rows.ToString(Formatting.None);
    }
    private static JObject Link(ServiceSupportLinkSnapshot link) => new() { ["hub"] = link.Hub.GetInstanceID(),
        ["support"] = link.Support.GetInstanceID(), ["tag"] = link.HubTag, ["id"] = link.SupportId, ["features"] = new JArray(link.FeatureTags) };
    private static string Capture(Action action) { try { action(); return "value"; } catch (Exception error) { return "error:" + error.GetType().FullName + ":" + error.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class World : IBuildingWorldQuery
    {
        public int BuildingVersion { get; set; }
        internal IReadOnlyList<BuildableObject> Values;
        public IReadOnlyList<BuildableObject> Buildings => Values;
    }
    private sealed class Rooms : IRoomLayoutCache
    {
        internal RoomInstance Room;
        public RoomLayout GetLayout(Grid grid) => new(Room == null ? Array.Empty<RoomInstance>() : new[] { Room });
        public bool TryGetRoom(BuildableObject building, out RoomInstance room) { room = Room; return room != null; }
        public bool TryGetRoom(Grid grid, Vector2Int cell, out RoomInstance room) { room = null; return false; }
        public void Clear() => Room = null;
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly World World = new(); internal readonly Rooms Rooms = new();
        internal readonly BuildableObject[] Parts; internal readonly Grid[] Grids;
        internal Fixture(int count, int grids, bool operational)
        {
            Grids = Enumerable.Range(0, grids).Select(_ => new Grid(3, 1)).ToArray();
            Parts = new BuildableObject[count]; World.Values = Parts;
            BuildingSO hub = null, support = null;
            if (operational)
            {
                hub = AssetDatabase.LoadAssetAtPath<BuildingSO>("Assets/Resources/SO/Building/Modular/H03_세면대.asset");
                string tag = hub.GetAbility<BuildingServiceHubAbility>().ServiceHubTag;
                support = new ResourceGameContentCatalog(new UnityGameContentRootLoader()).GetAll<BuildingSO>()
                    .First(data => data.GetAbility<BuildingServiceSupportAbility>() is { } ability && ability.SupportsHub(tag) && ability.featureTags?.Length > 0);
            }
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Service link detached QA"); go.SetActive(false);
                var part = Parts[i] = go.AddComponent<BuildableObject>();
                if (operational)
                {
                    part.ConstructPersistentIdentity(new GuidPersistentIdGenerator());
                    CharacterAiEditorTestDependencies.Inject(part); part.Initialization(i == 0 ? hub : support, new Vector2Int(i, 0));
                }
                part.SetGrid(Grids[operational ? 0 : i % grids]);
            }
            if (operational) Rooms.Room = new RoomInstance(53001, new[] { Vector2Int.zero, Vector2Int.right }, Parts, new[] { Parts[0] }, Array.Empty<BuildableObject>(), 2, 0);
        }
        public void Dispose() { foreach (var part in Parts) if (part != null) UnityEngine.Object.DestroyImmediate(part.gameObject); }
    }
    private sealed class ThrowingBuildings : IReadOnlyList<BuildableObject>
    {
        private readonly IReadOnlyList<BuildableObject> source;
        internal ThrowingBuildings(IReadOnlyList<BuildableObject> source) => this.source = source;
        public int Count => source.Count; public BuildableObject this[int index] => source[index];
        public IEnumerator<BuildableObject> GetEnumerator() { yield return source[0]; throw new InvalidOperationException("qa:service-grid-enumeration"); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
#endif
