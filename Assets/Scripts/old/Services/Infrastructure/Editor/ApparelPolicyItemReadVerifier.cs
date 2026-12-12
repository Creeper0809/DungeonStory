#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

public static class ApparelPolicyItemReadVerifier
{
    internal static JObject VerifyIndividualReads(DungeonRuntimeLifetimeScope gameplay, IReadOnlyList<CharacterActor> actors)
    {
        JObject result = VerifyActualReadOnly(gameplay, actors);
        var source = gameplay.Container.Resolve<CharacterApparelAggregate>();
        var items = gameplay.Container.Resolve<IWorldItemStackRuntime>();
        var all = items.GetAllStacks();
        var ids = all.Select(row => new ItemInstanceId(row.ItemInstanceId)).Take(4)
            .Concat(new[] { default(ItemInstanceId), new ItemInstanceId("item:qa:missing-apparel") }).ToArray();
        var method = typeof(CharacterApparelAggregate).GetMethod("FindStack", Flags);
        int checks = 0;
        foreach (var id in ids)
        {
            var expected = all.FirstOrDefault(row => string.Equals(row.ItemInstanceId, id.Value, StringComparison.Ordinal));
            var selected = (WorldItemStackSnapshot)method.Invoke(source, new object[] { id, null });
            string View(WorldItemStackSnapshot row) => row == null ? "null" : JsonConvert.SerializeObject(new {
                row.StackId, row.ItemInstanceId, row.ItemId, row.Quantity, row.ReservedQuantity,
                row.State, row.DestinationId, row.Forbidden, row.Components });
            Require(View(expected) == View(selected), "Individual apparel lookup changed the first matching record.");
            if (selected != null)
            {
                selected.Quantity++;
                Require(View(expected) == View((WorldItemStackSnapshot)method.Invoke(source, new object[] { id, null })),
                    "Individual apparel read exposed mutable cached state.");
            }
            checks++;
        }
        result["individual_stack_checks"] = checks;
        result["passed"] = true;
        return result;
    }

    internal const string BeforeName = "Audit.ApparelPolicy.Before", AfterName = "Audit.ApparelPolicy.After";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type ScopeType = typeof(CharacterApparelAggregate).GetNestedType("PolicyItemRead", BindingFlags.NonPublic);
    private static readonly Func<IWorldItemStackRuntime, IApparelDefinitionCatalog, IEnumerable<CharacterApparelRecord>, object> NewRead = BindFactory();
    private static readonly Func<object, IReadOnlyList<WorldItemStackSnapshot>> Read = BindRead();
    private static int consumed;

    internal const string FilterBeforeName = "Audit.ApparelFilter.AllGarments";
    internal const string FilterAfterName = "Audit.ApparelFilter.PolicyCandidates";

    internal static Action CreateCandidateFilterProbe(CharacterApparelAggregate source, out string report)
    {
        var items = Field<IWorldItemStackRuntime>(source, "items");
        Require(items is IWorldItemFilteredSnapshotQuery, "Actual filtered item query unavailable.");
        var filtered = (IWorldItemFilteredSnapshotQuery)items;
        var catalog = Field<IApparelDefinitionCatalog>(source, "catalog");
        var records = Field<CharacterApparelAggregateStateStore>(source, "stateStore").Current.Characters;
        var referenced = new HashSet<string>(records.Values.SelectMany(record =>
            record.Equipped.Select(value => value.itemInstanceId ?? string.Empty)
                .Concat(record.DirectPreferences.Select(value => value.ItemInstanceId.Value))), StringComparer.Ordinal);
        bool OldMatches(string item, string instance) => catalog.TryGetByItemId(item, out _)
            || referenced.Contains(instance ?? string.Empty);
        Func<string, string, bool> BindMatches(object scope) => (Func<string, string, bool>)ScopeType
            .GetMethod("Matches", Flags).CreateDelegate(typeof(Func<string, string, bool>), scope);
        object scope = CreateRead(source);
        var currentMatches = BindMatches(scope);
        var oldRows = filtered.GetFilteredSnapshots(OldMatches);
        var newRows = filtered.GetFilteredSnapshots(currentMatches);
        var expected = oldRows.Where(row => referenced.Contains(row.ItemInstanceId ?? string.Empty)
            || (catalog.TryGetByItemId(row.ItemId, out var definition)
                && (definition.UseTags & (ApparelUseTag.Daily | ApparelUseTag.Work)) != 0)).ToArray();
        string PolicyRows(IEnumerable<WorldItemStackSnapshot> rows) => JsonConvert.SerializeObject(rows.Select(row => new {
            row.StackId, row.ItemInstanceId, row.ItemId, row.ContentRevision, row.ReservationRevision,
            row.State, row.Quantity, row.ReservedQuantity, row.Forbidden, row.DestinationId, row.Components }));
        Require(PolicyRows(expected) == PolicyRows(newRows),
            "Apparel filter changed relevant candidate data/order.");
        var fingerprint = BindCurrent(source);
        var ids = records.Where(pair => pair.Value.Equipped.Count > 0 || pair.Value.DirectPreferences.Count > 0)
            .Select(pair => pair.Key).Take(3).Concat(records.Keys.Take(3)).Distinct().ToArray();
        foreach (var id in ids)
            Require(fingerprint(id, null) == fingerprint(id, scope), "Full/filtered policy fingerprint changed.");
        {
            var underwear = catalog.Definitions.First(value => value != null
                && (value.UseTags & (ApparelUseTag.Daily | ApparelUseTag.Work)) == 0);
            var dailyOrWork = catalog.Definitions.First(value => value != null
                && (value.UseTags & (ApparelUseTag.Daily | ApparelUseTag.Work)) != 0);
            var record = new CharacterApparelRecord();
            record.Equipped.Add(new EquippedApparelSaveData { itemInstanceId = "qa:equipped" });
            record.DirectPreferences.Add(new CharacterApparelDirectPreference { ItemInstanceId = new ItemInstanceId("qa:preferred") });
            var matches = BindMatches(NewRead(items, catalog, new[] { record }));
            Require(!matches(underwear.PhysicalItemId, "qa:unreferenced")
                && matches(underwear.PhysicalItemId, "qa:equipped")
                && matches(underwear.PhysicalItemId, "qa:preferred")
                && matches(dailyOrWork.PhysicalItemId, "qa:candidate")
                && matches("qa:unknown-definition", "qa:equipped")
                && !matches("qa:unknown-definition", "qa:unreferenced"),
                "Referenced clothing or purpose candidate boundary changed.");
        }
        report = $"PASS_APPAREL_CANDIDATE_FILTER; actualOldRows={oldRows.Count}; actualNewRows={newRows.Count}; fingerprintActors={ids.Length}; referenced/purpose/data/order=PASS; snapshot filter only, not whole command or natural frequency";
        var before = new ProfilerMarker(FilterBeforeName); var after = new ProfilerMarker(FilterAfterName);
        Func<string, string, bool> oldMatches = OldMatches;
        IReadOnlyList<WorldItemStackSnapshot> retainedBefore = null, retainedAfter = null;
        int calls = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Run(false); Run(true); } else { Run(true); Run(false); }
            void Run(bool narrow)
            {
                using ((narrow ? after : before).Auto())
                {
                    if (narrow) retainedAfter = filtered.GetFilteredSnapshots(currentMatches);
                    else retainedBefore = filtered.GetFilteredSnapshots(oldMatches);
                }
                consumed += (narrow ? retainedAfter : retainedBefore).Count;
            }
        };
    }

    internal static JObject VerifyControlled()
    {
        var lifecycle = VerifyScopeBoundaries();
        var commonScope = VerifyCommonFingerprintScope();
        var candidateLimit = VerifyCandidateLimit();
        using var fixture = new Fixture();
        var pair = new PolicyPair(fixture.Source);
        var cases = new JArray();
        void Check(string name) { pair.Check(); cases.Add(name); }
        Check("initial cold automatic policy"); Check("stable policy");
        string stack = fixture.Stack;
        fixture.Items.SetForbidden(stack, true); Check("forbidden");
        fixture.Items.SetForbidden(stack, false); Check("unforbidden");
        var record = fixture.Repository.Records.Single(value => value.stackId == stack);
        record.reservedQuantity = 1; fixture.Repository.MarkChanged(); Check("reservation");
        record.reservedQuantity = 0; fixture.Repository.MarkChanged(); Check("reservation released");
        Require(fixture.Items.TryRouteStackToDestination(stack, WorldItemStackState.Stored, "qa:apparel-policy", Vector2Int.zero, out _), "Controlled route failed.");
        Check("route and destination");
        record.quantity = 0; fixture.Repository.MarkChanged(); Check("zero quantity filtered");
        record.quantity = 1; fixture.Repository.MarkChanged(); Check("quantity restored");
        var garment = (ApparelInstanceState)typeof(CharacterApparelAggregate).GetMethod("CreateLegacyState", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { fixture.Definition, ApparelSizeClass.Medium });
        garment.contamination = 60f;
        Require(fixture.Items.TrySetInstanceComponent(stack, ApparelItemStateCodec.Create(garment)), "Controlled condition change failed.");
        Check("apparel component condition changed");
        garment.contamination = 0f;
        Require(fixture.Items.TrySetInstanceComponent(stack, ApparelItemStateCodec.Create(garment)), "Controlled condition recovery failed.");
        Check("apparel component condition recovered");
        var saved = fixture.Items.Capture(); fixture.Items.Restore(saved); Check("official physical restore");
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        {
            var state = store.Current.Copy(); var policy = state.Characters[pair.Ids[0]];
            policy.Purpose = ApparelSelectionPurpose.Work;
            policy.DirectPreferences.Add(new CharacterApparelDirectPreference { Purpose = ApparelSelectionPurpose.Work,
                Layer = fixture.Definition.Layer, OccupiedPoints = fixture.Definition.OccupiedPoints,
                ItemInstanceId = new ItemInstanceId(fixture.Items.GetAllStacks().Single(s => s.StackId == stack).ItemInstanceId) });
            store.Replace(state);
        }
        Check("work purpose and direct preference");
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        {
            var state = store.Current.Copy(); state.Characters[pair.Ids[0]].TemporaryOverride =
                new CharacterApparelTemporaryOverride { OverrideItemInstanceId = new ItemInstanceId("item-instance:qa:temporary"), Source = "qa" };
            store.Replace(state);
        }
        Check("temporary override");
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        { var state = store.Current.Copy(); state.Characters[pair.Ids[0]].TemporaryOverride = null; state.Characters[pair.Ids[0]].DirectPreferences.Clear(); store.Replace(state); }
        Check("override and preference cleared");
        pair.World.Version = int.MinValue; Check("character revision minimum");
        pair.World.Version = int.MaxValue - 1; Check("character revision maximum");
        pair.World.Values = pair.World.Values.Reverse().ToArray(); Check("world enumeration reordered");
        pair.World.Values = pair.World.Values.Take(1).ToArray(); Check("actor removed from world");
        var detached = JsonConvert.SerializeObject(fixture.Items.Capture());
        var first = fixture.Items.GetAllStacks(); var second = fixture.Items.GetAllStacks();
        Require(!ReferenceEquals(first, second) && !ReferenceEquals(first[0], second[0]), "Public physical snapshots stopped being fresh.");
        first[0].Quantity += 17;
        Require(detached == JsonConvert.SerializeObject(fixture.Items.Capture()), "Public snapshot mutation changed physical state.");
        var cpu = Measure(new PolicyPair(fixture.Source), 4);
        return new JObject { ["status"] = "PASS_APPAREL_POLICY_ITEM_READ_CONTROLLED", ["state_cases"] = cases,
            ["snapshot_lifecycle"] = lifecycle, ["common_fingerprint_scope"] = commonScope,
            ["bounded_candidate_availability"] = candidateLimit,
            ["full_frozen_B53_aggregate"] = true,
            ["public_physical_snapshots_fresh"] = true, ["physical_owner_unchanged_by_queries"] = true,
            ["no_scope_field_on_owner"] = typeof(CharacterApparelAggregate).GetFields(Flags).All(f => f.FieldType != ScopeType),
            ["controlled_cpu"] = cpu, ["allocationMeasured"] = false,
            ["scope"] = "Real physical runtime and two detached fixture actors; unavailable-candidate port prevents physical commands during full original/current policy comparison. Public choices/fingerprints/policies/saved apparel compare after mutations. Actual real selection/recovery runs separately." };
    }

    internal static JObject VerifySelection(DungeonRuntimeLifetimeScope gameplay)
    {
        var selection = (Func<DungeonRuntimeLifetimeScope, bool, bool, JObject>)typeof(Wim003ApparelConditionRuntimeDebugScenarios)
            .GetMethod("RunProtected", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<DungeonRuntimeLifetimeScope, bool, bool, JObject>));
        return selection(gameplay, true, false);
    }

    internal static JObject VerifyActual(DungeonRuntimeLifetimeScope gameplay, IReadOnlyList<CharacterActor> actors) =>
        VerifyActualCore(gameplay, actors, verifySelection: true);

    internal static JObject VerifyActualReadOnly(DungeonRuntimeLifetimeScope gameplay, IReadOnlyList<CharacterActor> actors) =>
        VerifyActualCore(gameplay, actors, verifySelection: false);

    private static JObject VerifyActualCore(DungeonRuntimeLifetimeScope gameplay, IReadOnlyList<CharacterActor> actors, bool verifySelection)
    {
        var source = gameplay.Container.Resolve<CharacterApparelAggregate>();
        var reference = Reference(source, Field<CharacterApparelAggregateStateStore>(source, "stateStore"),
            Field<ICharacterWorldQuery>(source, "characters"), Field<IApparelAvailabilityIndex>(source, "availability"));
        var old = BindBefore(reference); var current = BindCurrent(source); object scope = CreateRead(source);
        string owner = JsonConvert.SerializeObject(gameplay.Container.Resolve<IWorldItemStackRuntime>().Capture());
        int matched = 0;
        foreach (var actor in actors)
        { var id = CharacterPersistentIdentity.Require(actor); Require(old(id) == current(id, scope), "Actual policy fingerprint changed."); matched++; }
        Require(owner == JsonConvert.SerializeObject(gameplay.Container.Resolve<IWorldItemStackRuntime>().Capture()), "Actual policy read changed physical state.");
        var result = VerifyControlled(); result["status"] = "PASS_APPAREL_POLICY_ITEM_READ_ACTUAL";
        result["actual_actor_fingerprints_equal"] = matched;
        result["actual_cpu"] = Measure(new PolicyPair(source), 4);
        if (verifySelection)
        {
            result["real_selection_evidence"] = VerifySelection(gameplay);
            result["real_automatic_selection_and_service_recovery"] = true;
        }
        result["actual_scope"] = verifySelection
            ? "Paused read comparison and protected real selection/recovery; original physical/apparel state restored."
            : "Paused read comparison and controlled policies; real selection/recovery runs separately at party commit before autonomous reservations.";
        return result;
    }

    internal static Action CreateRawProbe(CharacterApparelAggregate source) => CreateRawProbe(source, out _);

    internal static Action CreateRawProbe(CharacterApparelAggregate source, out JObject probeScope)
    {
        var pair = new PolicyPair(source); bool reverse = false;
        probeScope = new JObject { ["actor_count"] = pair.Ids.Length,
            ["plain_policies"] = pair.AfterStore.Current.Characters.Values.Count(record =>
                record.Equipped.Count == 0 && record.DirectPreferences.Count == 0),
            ["physical_stacks"] = Field<IWorldItemStackRuntime>(source, "items").GetAllStacks().Count,
            ["scope"] = "Detached policy stores over actual actors/items; unavailable candidates prevent physical commands; force character revision per pass; alternate original/current order." };
        return () =>
        {
            if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
            reverse = !reverse;
            void Run(bool optimized)
            {
                pair.World.Version++;
                using ((optimized ? After : Before).Auto())
                { if (optimized) pair.Current.RefreshAutomaticSelections(); else pair.Original.RefreshAutomaticSelections(); consumed++; }
            }
        };
    }

    private static JObject VerifyCandidateLimit()
    {
        using var fixture = new Fixture();
        var state = (ApparelInstanceState)typeof(CharacterApparelAggregate)
            .GetMethod("CreateLegacyState", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { fixture.Definition, ApparelSizeClass.Medium });
        Require(fixture.Items.TrySetInstanceComponent(fixture.Stack, ApparelItemStateCodec.Create(state)),
            "Candidate-limit free garment setup failed.");
        state.craftsmanshipQuality = Enum.GetValues(typeof(CraftsmanshipQualityTier))
            .Cast<CraftsmanshipQualityTier>().OrderBy(value => (int)value).Last();
        var blocked = new List<string>();
        for (int index = 0; index < 8; index++)
        {
            string stack = WorldItemRepositoryEditorAccess.AddStack(fixture.Repository, fixture.Definition.PhysicalItemId,
                1, WorldItemStackState.Loose, itemInstanceId: "item-instance:qa:candidate-limit:" + index,
                components: new[] { ApparelItemStateCodec.Create(state) });
            fixture.Items.SetForbidden(stack, true); blocked.Add(stack);
        }
        var content = new ResourceGameContentCatalog(new UnityGameContentRootLoader());
        var availability = new ApparelAvailabilityIndex(fixture.Items, Field<IApparelDefinitionCatalog>(fixture.Source, "catalog"),
            new ResourceTextileMaterialCatalog(content));
        var query = new ApparelSelectionQuery((AnatomyAttachmentPoint)uint.MaxValue, ApparelSizeClass.Medium,
            fixture.Definition.Layer, ApparelUseTag.None, TextileMaterialTag.None, CraftsmanshipQualityTier.Awful);
        var candidates = new ApparelCandidate[8];
        int checks = 0;
        void CheckFree()
        {
            int count = availability.FindCandidates(query, candidates);
            Require(candidates.Take(count).Any(value => value.StackId == fixture.Stack)
                && candidates.Take(count).All(value => !blocked.Contains(value.StackId)),
                "Unavailable garments consumed the bounded candidate list ahead of a free garment.");
            checks++;
        }
        CheckFree();
        foreach (string id in blocked)
        {
            var record = fixture.Repository.Records.Single(value => value.stackId == id);
            record.forbidden = false; record.state = WorldItemStackState.Stored;
            record.destinationId = CharacterApparelAggregate.EquippedDestinationPrefix + "qa:other";
        }
        fixture.Repository.MarkChanged(); availability.Invalidate(); CheckFree();
        fixture.Items.SetForbidden(fixture.Stack, true); availability.Invalidate();
        Require(availability.FindCandidates(query, candidates) == 0, "Blocked last garment remained available."); checks++;
        fixture.Items.SetForbidden(fixture.Stack, false); availability.Invalidate(); CheckFree();
        return new JObject { ["checks"] = checks, ["blocked_before_free"] = 8,
            ["forbidden_and_equipped_excluded_before_limit"] = true };
    }

    private static JObject VerifyCommonFingerprintScope()
    {
        using var fixture = new Fixture();
        var pair = new PolicyPair(fixture.Source);
        var original = BindBefore(pair.Original);
        var current = BindCurrent(pair.Current);
        object read = CreateRead(pair.Current);
        int stages = 0;
        void Check()
        {
            foreach (CharacterId id in pair.Ids)
                Require(original(id) == current(id, read), "Common policy fingerprint differs from original.");
            stages++;
        }
        Check(); Check();
        fixture.Items.SetForbidden(fixture.Stack, true);
        Check();
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        {
            var state = store.Current.Copy(); state.Characters[pair.Ids[0]].Purpose = ApparelSelectionPurpose.Work;
            store.Replace(state);
        }
        Check();
        string instanceId = fixture.Items.GetAllStacks().Single(value => value.StackId == fixture.Stack).ItemInstanceId;
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        {
            var state = store.Current.Copy(); state.Characters[pair.Ids[0]].DirectPreferences.Add(
                new CharacterApparelDirectPreference { Purpose = ApparelSelectionPurpose.Work, Layer = fixture.Definition.Layer,
                    OccupiedPoints = fixture.Definition.OccupiedPoints, ItemInstanceId = new ItemInstanceId(instanceId) });
            store.Replace(state);
        }
        Check();
        foreach (var store in new[] { pair.BeforeStore, pair.AfterStore })
        {
            var state = store.Current.Copy(); state.Characters[pair.Ids[0]].DirectPreferences.Clear(); store.Replace(state);
        }
        Check();
        return new JObject { ["stages"] = stages, ["same_scope_item_version_refresh"] = true,
            ["purpose_and_personal_preference_boundaries"] = true, ["original_strings_equal"] = true };
    }

    private static JObject VerifyScopeBoundaries()
    {
        int version = 0, calls = 0, comparisons = 0; bool fail = false, returnNull = false, changeDuringRead = false;
        var value = new WorldItemStackSnapshot { Quantity = 3, Components = Array.Empty<ItemInstanceComponentSaveData>() };
        var port = Proxy<IWorldItemStackRuntime>((method, args) =>
        {
            if (method.Name == "get_ItemStackVersion") return version;
            if (method.Name == "GetAllStacks")
            { calls++; if (fail) throw new InvalidOperationException("qa:apparel-read"); if (changeDuringRead) { version++; changeDuringRead = false; }
                return returnNull ? null : new[] { value.Clone() }; }
            throw new InvalidOperationException("Unexpected scope port call: " + method.Name);
        });
        object scope = NewRead(port, null, Array.Empty<CharacterApparelRecord>()); Require(calls == 0, "Snapshot was eagerly captured."); comparisons++;
        var first = Read(scope); Require(calls == 1 && ReferenceEquals(first, Read(scope)) && calls == 1, "Same revision was copied twice."); comparisons++;
        value.Quantity = 9; version++; var second = Read(scope);
        Require(calls == 2 && second[0].Quantity == 9 && first[0].Quantity == 3 && !ReferenceEquals(first, second), "Changed revision lost detached ownership."); comparisons++;
        version++; fail = true; Require(Capture(() => Read(scope)).Contains("qa:apparel-read"), "Capture failure was hidden."); comparisons++;
        fail = false; value.Quantity = 11; var retry = Read(scope);
        Require(calls == 4 && retry[0].Quantity == 11 && second[0].Quantity == 9, "Failed snapshot poisoned retry or held values."); comparisons++;
        foreach (int revision in new[] { int.MinValue, int.MaxValue, 0 })
        { version = revision; int prior = calls; Require(!ReferenceEquals(retry, Read(scope)) && calls == prior + 1, "Revision boundary was missed."); retry = Read(scope); comparisons++; }
        object nested = NewRead(port, null, Array.Empty<CharacterApparelRecord>()); Require(!ReferenceEquals(Read(scope), Read(nested)), "Independent scopes shared mutable snapshots."); comparisons++;
        returnNull = true; version++; int beforeNull = calls;
        Require(Read(scope) == null && Read(scope) == null && calls == beforeNull + 2, "Null capture was converted or cached."); comparisons++;
        returnNull = false; changeDuringRead = true; version++; int beforeChange = calls; Read(scope); Read(scope);
        Require(calls == beforeChange + 2, "A revision changed during capture was incorrectly stamped current."); comparisons++;
        return new JObject { ["comparisons"] = comparisons, ["port_calls"] = calls, ["matched_capture_failures"] = 1,
            ["lazy_same_revision_mutation_retry_int_boundaries_nested_null_mid_capture"] = true };
    }

    private static JArray Measure(PolicyPair pair, int passes)
    {
        var rows = new JArray();
        for (int i = 0; i < 4; i++) { pair.World.Version++; pair.Original.RefreshAutomaticSelections(); pair.World.Version++; pair.Current.RefreshAutomaticSelections(); }
        for (int index = 0; index < 8; index++)
        {
            if ((index & 1) == 0) { Run(false); Run(true); } else { Run(true); Run(false); }
            void Run(bool optimized)
            {
                int gc = GC.CollectionCount(0); var watch = Stopwatch.StartNew();
                for (int i = 0; i < passes; i++) { pair.World.Version++; if (optimized) pair.Current.RefreshAutomaticSelections(); else pair.Original.RefreshAutomaticSelections(); consumed++; }
                watch.Stop(); rows.Add(new JObject { ["pair"] = index, ["variant"] = optimized ? "reuse" : "b53", ["calls"] = passes,
                    ["actors"] = pair.Ids.Length, ["ms"] = watch.Elapsed.TotalMilliseconds, ["gen0"] = GC.CollectionCount(0) - gc });
            }
        }
        return rows;
    }

    private sealed class PolicyPair
    {
        internal readonly World World; internal readonly CharacterId[] Ids;
        internal readonly CharacterApparelAggregateStateStore BeforeStore = new(new DungeonRuntimeAggregateRootStore()), AfterStore = new(new DungeonRuntimeAggregateRootStore());
        internal readonly ApparelPolicyB53Reference Original; internal readonly CharacterApparelAggregate Current;
        private readonly Func<CharacterId, string> before; private readonly Func<CharacterId, object, string> after;
        private readonly IWorldItemStackRuntime items;
        internal PolicyPair(CharacterApparelAggregate source)
        {
            World = new World(Field<ICharacterWorldQuery>(source, "characters").Characters.ToArray());
            Ids = World.Values.Where(a => a != null).Select(CharacterPersistentIdentity.Require).Distinct().OrderBy(id => id.Value, StringComparer.Ordinal).ToArray();
            Original = Reference(source, BeforeStore, World, new Unavailable());
            Current = CurrentFor(source, AfterStore, World, new Unavailable());
            before = BindBefore(Original); after = BindCurrent(Current); items = Field<IWorldItemStackRuntime>(source, "items");
            Check();
        }
        internal void Check()
        {
            string owner = JsonConvert.SerializeObject(items.Capture()); World.Version++;
            Original.RefreshAutomaticSelections(); Current.RefreshAutomaticSelections();
            Require(JsonConvert.SerializeObject(Original.CaptureApparel()) == JsonConvert.SerializeObject(Current.CaptureApparel())
                && JsonConvert.SerializeObject(Original.CaptureApparelPolicies()) == JsonConvert.SerializeObject(Current.CaptureApparelPolicies()), "Saved apparel/policy changed.");
            object scope = CreateRead(Current);
            foreach (var id in Ids)
            {
                Require(before(id) == after(id, scope), "Original policy fingerprint bytes changed.");
                Require(JsonConvert.SerializeObject(Original.GetPolicy(id)) == JsonConvert.SerializeObject(Current.GetPolicy(id)), "Policy/failure projection changed.");
                foreach (ApparelSelectionPurpose purpose in Enum.GetValues(typeof(ApparelSelectionPurpose)))
                    Require(JsonConvert.SerializeObject(Original.GetPolicyChoices(id, purpose)) == JsonConvert.SerializeObject(Current.GetPolicyChoices(id, purpose)), "Policy choice order/availability changed.");
            }
            Require(owner == JsonConvert.SerializeObject(items.Capture()), "Controlled policy comparison mutated physical owner.");
        }
    }
    private static T Field<T>(CharacterApparelAggregate owner, string name) => (T)typeof(CharacterApparelAggregate).GetField(name, Flags).GetValue(owner);
    private static ApparelPolicyB53Reference Reference(CharacterApparelAggregate source, CharacterApparelAggregateStateStore store, ICharacterWorldQuery world, IApparelAvailabilityIndex availability)
        => new(store, Field<IApparelDefinitionCatalog>(source, "catalog"), Field<IAnatomyAttachmentQuery>(source, "anatomy"), Field<IWorldItemStackRuntime>(source, "items"),
            Field<IPhysicalItemRestoreCandidateStackQuery>(source, "restoreCandidateItems"), world, availability, Field<CharacterIdentityEventPublisher>(source, "identityEvents"),
            Field<IGameCalendar>(source, "calendar"), Field<ApparelChangePublicationRuntime>(source, "publications"));
    private static CharacterApparelAggregate CurrentFor(CharacterApparelAggregate source, CharacterApparelAggregateStateStore store, ICharacterWorldQuery world, IApparelAvailabilityIndex availability)
        => new(store, Field<IApparelDefinitionCatalog>(source, "catalog"), Field<IAnatomyAttachmentQuery>(source, "anatomy"), Field<IWorldItemStackRuntime>(source, "items"),
            Field<IPhysicalItemRestoreCandidateStackQuery>(source, "restoreCandidateItems"), world, availability, Field<CharacterIdentityEventPublisher>(source, "identityEvents"),
            Field<IGameCalendar>(source, "calendar"), Field<ApparelChangePublicationRuntime>(source, "publications"));
    private static Func<CharacterId, string> BindBefore(ApparelPolicyB53Reference source) =>
        (Func<CharacterId, string>)typeof(ApparelPolicyB53Reference).GetMethod("BuildPolicyFingerprint", Flags).CreateDelegate(typeof(Func<CharacterId, string>), source);
    private static object CreateRead(CharacterApparelAggregate source) => NewRead(
        Field<IWorldItemStackRuntime>(source, "items"), Field<IApparelDefinitionCatalog>(source, "catalog"),
        Field<CharacterApparelAggregateStateStore>(source, "stateStore").Current.Characters.Values);

    private static Func<IWorldItemStackRuntime, IApparelDefinitionCatalog, IEnumerable<CharacterApparelRecord>, object> BindFactory()
    {
        var method = new DynamicMethod("QA_NewPolicyItemRead", typeof(object), new[] { typeof(IWorldItemStackRuntime), typeof(IApparelDefinitionCatalog), typeof(IEnumerable<CharacterApparelRecord>) }, typeof(ApparelPolicyItemReadVerifier), true);
        var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Newobj, ScopeType.GetConstructor(Flags, null, new[] { typeof(IWorldItemStackRuntime), typeof(IApparelDefinitionCatalog), typeof(IEnumerable<CharacterApparelRecord>) }, null)); il.Emit(OpCodes.Ret);
        return (Func<IWorldItemStackRuntime, IApparelDefinitionCatalog, IEnumerable<CharacterApparelRecord>, object>)method.CreateDelegate(typeof(Func<IWorldItemStackRuntime, IApparelDefinitionCatalog, IEnumerable<CharacterApparelRecord>, object>));
    }
    private static Func<object, IReadOnlyList<WorldItemStackSnapshot>> BindRead()
    {
        var method = new DynamicMethod("QA_ReadPolicyItems", typeof(IReadOnlyList<WorldItemStackSnapshot>), new[] { typeof(object) }, typeof(ApparelPolicyItemReadVerifier), true);
        var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, ScopeType); il.Emit(OpCodes.Call, ScopeType.GetMethod("Read", Flags)); il.Emit(OpCodes.Ret);
        return (Func<object, IReadOnlyList<WorldItemStackSnapshot>>)method.CreateDelegate(typeof(Func<object, IReadOnlyList<WorldItemStackSnapshot>>));
    }
    private static Func<CharacterId, object, string> BindCurrent(CharacterApparelAggregate source)
    {
        var method = new DynamicMethod("QA_PolicyFingerprint", typeof(string), new[] { typeof(CharacterApparelAggregate), typeof(CharacterId), typeof(object) }, typeof(ApparelPolicyItemReadVerifier), true);
        var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Castclass, ScopeType);
        il.Emit(OpCodes.Call, typeof(CharacterApparelAggregate).GetMethod("BuildPolicyFingerprint", Flags)); il.Emit(OpCodes.Ret);
        return (Func<CharacterId, object, string>)method.CreateDelegate(typeof(Func<CharacterId, object, string>), source);
    }
    private static string Capture(Action action) { try { action(); return "value"; } catch (Exception error) { return error.GetType().Name + ":" + error.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    public class PortProxy : DispatchProxy
    {
        public Func<MethodInfo, object[], object> Handler;
        protected override object Invoke(MethodInfo method, object[] args) => Handler(method, args);
    }
    private static T Proxy<T>(Func<MethodInfo, object[], object> handler) where T : class
    { T port = DispatchProxy.Create<T, PortProxy>(); ((PortProxy)(object)port).Handler = handler; return port; }
    private sealed class World : ICharacterWorldQuery
    {
        internal CharacterActor[] Values; internal int Version;
        internal World(CharacterActor[] actors) => Values = actors;
        public int CharacterVersion => Version; public IReadOnlyList<CharacterActor> Characters => Values;
    }
    private sealed class Unavailable : IApparelAvailabilityIndex
    {
        public int ApparelStockVersion => 0;
        public int FindCandidates(ApparelSelectionQuery query, Span<ApparelCandidate> destination) => 0;
        public void Invalidate() { }
    }
    private sealed class Attachment : IAnatomyAttachmentQuery
    {
        public AnatomyAttachmentPoint GetAvailablePoints(CharacterId id) => (AnatomyAttachmentPoint)uint.MaxValue;
        public ApparelBodyForm GetBodyForm(CharacterId id) => ApparelBodyForm.Any;
        public ApparelSizeClass GetSize(CharacterId id) => ApparelSizeClass.Medium;
        public bool CanEquip(CharacterId id, ApparelDefinitionSO definition, ApparelInstanceState instance, out ApparelFitAssessment assessment, out DomainFailure failure)
            => throw new InvalidOperationException("Unavailable-candidate fixture must not plan equipment.");
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly WorldItemStackRuntime Items; internal readonly WorldItemRepository Repository;
        internal readonly CharacterApparelAggregate Source; internal readonly ApparelDefinitionSO Definition; internal readonly string Stack;
        private readonly GameObject[] actors = new GameObject[2];
        internal Fixture()
        {
            Items = PhysicalItemDebugScenarios.CreateRuntimeForCrossDomainFixture(out var repository, out CombatEquipmentRuntime _); Repository = repository; Items.Start();
            var content = new ResourceGameContentCatalog(new UnityGameContentRootLoader()); var catalog = new ResourceApparelDefinitionCatalog(content);
            Definition = catalog.Definitions.First(d => (d.UseTags & (ApparelUseTag.Daily | ApparelUseTag.Work)) != 0);
            Stack = WorldItemRepositoryEditorAccess.AddStack(Repository, Definition.PhysicalItemId, 1, WorldItemStackState.Loose,
                itemInstanceId: "item-instance:qa:apparel-policy:one");
            WorldItemRepositoryEditorAccess.AddStack(Repository, DurableToolItemRules.HaulingHarness, 1, WorldItemStackState.Loose,
                itemInstanceId: "item-instance:qa:apparel-policy:other");
            var values = new CharacterActor[actors.Length];
            for (int i = 0; i < actors.Length; i++)
            { actors[i] = new GameObject("Apparel policy detached QA"); values[i] = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { actors[i] }); }
            var facts = new DomainFactDispatcher();
            Source = new CharacterApparelAggregate(new CharacterApparelAggregateStateStore(new DungeonRuntimeAggregateRootStore()), catalog, new Attachment(), Items, Items,
                new World(values), new Unavailable(), new CharacterIdentityEventPublisher(new GameEventBus()),
                Proxy<IGameCalendar>((m, a) => m.Name == "get_Day" ? 1 : throw new InvalidOperationException("Unexpected calendar read: " + m.Name)),
                new ApparelChangePublicationRuntime(facts, facts));
        }
        public void Dispose() { Items.Dispose(); foreach (var actor in actors) if (actor != null) UnityEngine.Object.DestroyImmediate(actor); }
    }
}
#endif
