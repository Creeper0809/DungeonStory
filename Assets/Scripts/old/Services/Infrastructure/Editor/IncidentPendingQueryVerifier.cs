#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class IncidentPendingQueryVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_INCIDENT_PENDING_QUERY_QA") == "1";
    internal static bool IsLookupFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_GUEST_EVENT_LOOKUP_QA") == "1";
    internal static bool IsFactionFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_FACTION_ADVANCE_QUERY_QA") == "1";
    internal static bool IsListsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_EVENT_LIST_SELECTION_QA") == "1";
    internal static readonly string[] ListMarkerNames = new[] { "ActualSeasonal", "ActualGuest", "SeasonalIdle100", "SeasonalOne100", "GuestIdle100", "GuestTwo100" }
        .SelectMany(group => new[] { "Audit.EventLists." + group + ".Before", "Audit.EventLists." + group + ".After" }).ToArray();
    internal static readonly string[] FactionMarkerNames = new[] { "Actual", "Idle100", "Material100" }
        .SelectMany(group => new[] { "Audit.FactionAdvance." + group + ".Before", "Audit.FactionAdvance." + group + ".After" }).ToArray();
    internal static readonly string[] LookupMarkerNames = new[] { "ActualIds", "Hit100", "Miss100", "Ids100" }
        .SelectMany(group => new[] { "Audit.GuestEventLookup." + group + ".Before", "Audit.GuestEventLookup." + group + ".After" }).ToArray();
    internal static readonly string[] MarkerNames = new[] { "Actual", "Idle100", "OnePending100" }
        .SelectMany(group => new[] { "Audit.IncidentQuery." + group + ".Before", "Audit.IncidentQuery." + group + ".After" }).ToArray();
    private static long consumed;

    internal static JObject VerifyListsActual(IObjectResolver container)
    {
        var actual = container.Resolve<V20CampaignRuntime>(); var catalog = container.Resolve<V20StoryContentCatalog>();
        int day = container.Resolve<IGameCalendar>().Day;
        CompareLists(OldManaEvents(actual, day), actual.GetManaLightningEvents(day));
        CompareLists(OldGuestEvents(actual), actual.GetGuestRequestDeliveryEvents());
        var actualGuest = actual.GetGuestRequestDeliveryEvents();
        int displayed = container.Resolve<IGuestRequestDeliveryQuery>().ActiveDeliveries.Count;
        Check(displayed == actualGuest.Count, "Actual delivery list count changed.");
        var scheduling = ManaLightningBuildingReadVerifier.VerifyActual(container);

        var roots = new DungeonRuntimeAggregateRootStore(); var campaign = new V20CampaignRuntime(roots, catalog);
        var seasonal = new[] { Occurrence("b", ObservedIncidentResponsePhase.None), Occurrence("a", ObservedIncidentResponsePhase.None),
            Occurrence("expired", ObservedIncidentResponsePhase.None), Occurrence("other", ObservedIncidentResponsePhase.None) };
        foreach (var row in seasonal.Take(3)) { row.seasonalManaLightning.configured = true; row.deadlineAbsoluteDay = 10; }
        seasonal[2].deadlineAbsoluteDay = 9;
        roots.Replace(new SeasonalEventAggregateState { Data = new SeasonalEventWorldSaveData { activeEvents = seasonal.ToList() } });
        var selected = campaign.GetManaLightningEvents(10);
        CompareLists(OldManaEvents(campaign, 10), selected);
        Check(selected.Select(value => value.instanceId).SequenceEqual(new[] { "a", "b" }), "Mana deadline or order changed.");
        var expectedMana = selected.Select(JsonUtility.ToJson).ToArray();
        selected[0].seasonalManaLightning.eligibleBuildingDefinitionIds.Add(9825);
        Check(expectedMana.SequenceEqual(campaign.GetManaLightningEvents(10).Select(JsonUtility.ToJson)), "Mana snapshot changed its owner.");
        CompareLists(OldManaEvents(campaign, 10), campaign.GetManaLightningEvents(10));
        Check(campaign.GetManaLightningEvents(11).Count == 0, "Expired mana event remained visible.");

        var phases = (GuestRequestDeliveryPhase[])Enum.GetValues(typeof(GuestRequestDeliveryPhase));
        var guests = phases.Select((phase, index) => { var row = Occurrence("guest:" + index, ObservedIncidentResponsePhase.None); row.guestDelivery.phase = phase; return row; }).Reverse().ToList();
        roots.Replace(new SocietyEventAggregateState { Data = new SocietyEventWorldSaveData { activeEvents = guests } });
        var deliveries = campaign.GetGuestRequestDeliveryEvents();
        CompareLists(OldGuestEvents(campaign), deliveries);
        Check(deliveries.Count == phases.Length - 1 && deliveries.Select(value => value.instanceId).SequenceEqual(campaign.GetGuestRequestDeliveryInstanceIds()),
            "Delivery phase or ID selection differs.");
        var expectedGuests = deliveries.Select(JsonUtility.ToJson).ToArray();
        deliveries[0].guestDelivery.sourceStackIds.Add("caller-mutation");
        Check(expectedGuests.SequenceEqual(campaign.GetGuestRequestDeliveryEvents().Select(JsonUtility.ToJson)), "Guest snapshot changed its owner.");
        CompareLists(OldGuestEvents(campaign), campaign.GetGuestRequestDeliveryEvents());
        roots.Replace(new SeasonalEventAggregateState()); roots.Replace(new SocietyEventAggregateState());
        Check(campaign.GetManaLightningEvents(10).Count == 0 && campaign.GetGuestRequestDeliveryEvents().Count == 0,
            "Replaced owner returned old selected events.");
        Check(NeutralSeasonalEventQuery.Instance.GetManaLightningEvents(10).Count == 0, "Neutral seasonal query changed.");
        return new JObject { ["status"] = "PASS_SELECTED_EVENT_LISTS", ["actualSeasonalEvents"] = actual.ActiveSeasonalEvents.Count,
            ["actualManaEvents"] = actual.GetManaLightningEvents(day).Count, ["actualSocietyEvents"] = actual.ActiveSocietyEvents.Count,
            ["actualGuestEvents"] = actualGuest.Count, ["actualDeliveryListCount"] = displayed,
            ["manaInclusiveDeadlineAndOrder"] = true, ["guestPhaseCases"] = phases.Length,
            ["detachedNestedSnapshots"] = true, ["ownerReplacement"] = true, ["manaScheduling"] = scheduling,
            ["scope"] = "Actual list queries/idle delivery list and production mana scheduling; selected DTO comparison, no rendered UI or physical delivery/fire completion claim." };
    }

    internal static Action CreateListRawProbe(IObjectResolver container)
    {
        var actual = container.Resolve<V20CampaignRuntime>(); var catalog = container.Resolve<V20StoryContentCatalog>();
        int day = container.Resolve<IGameCalendar>().Day;
        var idle = ListCampaign(catalog, day, false); var sparse = ListCampaign(catalog, day, true);
        var campaigns = new[] { actual, actual, idle, sparse, idle, sparse };
        var seasonal = new[] { true, false, true, true, false, false };
        var markers = ListMarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        for (int warm = 0; warm < 3; warm++) for (int group = 0; group < campaigns.Length; group++) { Read(group, true); Read(group, false); }
        return () =>
        {
            for (int group = 0; group < campaigns.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool before) { using (markers[group * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++) Read(group, before); }
        void Read(int group, bool before) => consumed += (seasonal[group]
            ? (before ? OldManaEvents(campaigns[group], day) : campaigns[group].GetManaLightningEvents(day))
            : (before ? OldGuestEvents(campaigns[group]) : campaigns[group].GetGuestRequestDeliveryEvents())).Count;
    }

    private static V20CampaignRuntime ListCampaign(V20StoryContentCatalog catalog, int day, bool sparse)
    {
        var roots = new DungeonRuntimeAggregateRootStore(); var campaign = new V20CampaignRuntime(roots, catalog);
        var seasonal = LookupRows(); foreach (var row in seasonal) { row.deadlineAbsoluteDay = day; row.guestDelivery.phase = GuestRequestDeliveryPhase.None; }
        if (sparse) { seasonal[50].seasonalManaLightning.configured = true; seasonal[50].seasonalManaLightning.riskWindowSeconds = 10f; }
        var society = LookupRows(); if (!sparse) foreach (var row in society) row.guestDelivery.phase = GuestRequestDeliveryPhase.None;
        roots.Replace(new SeasonalEventAggregateState { Data = new SeasonalEventWorldSaveData { activeEvents = seasonal } });
        roots.Replace(new SocietyEventAggregateState { Data = new SocietyEventWorldSaveData { activeEvents = society } });
        return campaign;
    }
    private static IReadOnlyList<V20ActiveEventSaveData> OldManaEvents(ISeasonalEventQuery query, int day) => query.ActiveSeasonalEvents
        .Where(value => value?.seasonalManaLightning?.configured == true && value.deadlineAbsoluteDay >= day)
        .OrderBy(value => value.instanceId, StringComparer.Ordinal).ToArray();
    private static IReadOnlyList<V20ActiveEventSaveData> OldGuestEvents(ISocietyEventQuery query) => query.ActiveSocietyEvents
        .Where(value => value != null && (value.guestDelivery?.phase ?? GuestRequestDeliveryPhase.None) != GuestRequestDeliveryPhase.None)
        .OrderBy(value => value.instanceId, StringComparer.Ordinal).ToArray();
    private static void CompareLists(IReadOnlyList<V20ActiveEventSaveData> expected, IReadOnlyList<V20ActiveEventSaveData> actual) =>
        Check(expected.Count == actual.Count && expected.Select(JsonUtility.ToJson).SequenceEqual(actual.Select(JsonUtility.ToJson)), "Selected event lists differ.");

    internal static JObject VerifyFactionActual(IObjectResolver container)
    {
        var catalog = container.Resolve<V20StoryContentCatalog>(); var actual = container.Resolve<V20CampaignRuntime>();
        var command = container.Resolve<IFactionContractDeliveryResolutionCommand>();
        bool expectedActual = OldFactionAdvance(actual, catalog);
        Check(command.RequiresAdvance == expectedActual && actual.RequiresFactionContractDeliveryAdvance == expectedActual,
            "Actual faction delivery command differs from the snapshot query.");
        if (!expectedActual)
        {
            string before = JsonUtility.ToJson(actual.CaptureFactions());
            new FactionContractDeliveryApplicationAdapter(container.Resolve<IGameClock>(), command,
                container.Resolve<IV20MilestoneWorldSnapshotQuery>(), container.Resolve<IGameCalendar>()).Start();
            Check(before == JsonUtility.ToJson(actual.CaptureFactions()), "Idle faction adapter changed owner state.");
        }
        var material = catalog.Contracts.First(FactionContractMaterialRules.HasMaterialRequirements);
        var nonMaterial = catalog.Contracts.FirstOrDefault(value => !FactionContractMaterialRules.HasMaterialRequirements(value));
        var roots = new DungeonRuntimeAggregateRootStore(); var campaign = new V20CampaignRuntime(roots, catalog); var cases = new JArray();
        Case("Empty", null, false);
        Case("Idle", new(), false);
        Case("PhysicalCommitted", new() { deliveryCommitPhase = FactionContractDeliveryCommitPhase.PhysicalCommitted }, true);
        Case("RewardPublished", new() { deliveryCommitPhase = FactionContractDeliveryCommitPhase.RewardPublished }, true);
        Case("Cleanup", new() { deliveryTerminalCleanupPending = true }, true);
        Case("MaterialContract", new() { activeContractId = material.StableId }, true);
        if (nonMaterial != null) Case("NonMaterialContract", new() { activeContractId = nonMaterial.StableId }, false);
        Case("UnknownContract", new() { activeContractId = "contract:qa:missing" }, false);
        Case("WhitespaceContract", new() { activeContractId = " " }, false);
        roots.Replace(new FactionCampaignAggregateState { Data = FactionRows(material.StableId) });
        Check(campaign.RequiresFactionContractDeliveryAdvance, "Replacement material work was not visible.");
        roots.Replace(new FactionCampaignAggregateState());
        Check(!campaign.RequiresFactionContractDeliveryAdvance, "Removed work remained visible.");
        return new JObject { ["status"] = "PASS_FACTION_ADVANCE_QUERY", ["actualFactions"] = actual.CaptureFactions().factions.Count,
            ["actualRequiresAdvance"] = expectedActual, ["actualIdleAdapterChecked"] = !expectedActual,
            ["cases"] = cases, ["ownerReplacement"] = true, ["readOnly"] = true,
            ["scope"] = "Read-only work guard and idle adapter; controlled query states, not physical shipment/reward/ACK or whole-world restoration." };

        void Case(string name, FactionCampaignStateSaveData row, bool expected)
        {
            var data = new FactionCampaignWorldSaveData(); if (row != null) data.factions.Add(row);
            roots.Replace(new FactionCampaignAggregateState { Data = data });
            string before = JsonUtility.ToJson(campaign.CaptureFactions());
            bool old = OldFactionAdvance(campaign, catalog), current = campaign.RequiresFactionContractDeliveryAdvance;
            Check(old == expected && current == expected && before == JsonUtility.ToJson(campaign.CaptureFactions()), name + ": guard or state changed.");
            cases.Add(new JObject { ["case"] = name, ["requiresAdvance"] = current });
        }
    }

    internal static Action CreateFactionRawProbe(IObjectResolver container)
    {
        var catalog = container.Resolve<V20StoryContentCatalog>();
        string material = catalog.Contracts.First(FactionContractMaterialRules.HasMaterialRequirements).StableId;
        var idleRoots = new DungeonRuntimeAggregateRootStore(); var idle = new V20CampaignRuntime(idleRoots, catalog);
        idleRoots.Replace(new FactionCampaignAggregateState { Data = FactionRows(null) });
        var materialRoots = new DungeonRuntimeAggregateRootStore(); var active = new V20CampaignRuntime(materialRoots, catalog);
        materialRoots.Replace(new FactionCampaignAggregateState { Data = FactionRows(material) });
        var campaigns = new[] { container.Resolve<V20CampaignRuntime>(), idle, active };
        var markers = FactionMarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        for (int warm = 0; warm < 3; warm++) foreach (var campaign in campaigns)
        { consumed += OldFactionAdvance(campaign, catalog) ? 1 : 0; consumed += campaign.RequiresFactionContractDeliveryAdvance ? 1 : 0; }
        return () =>
        {
            for (int group = 0; group < campaigns.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool before)
        { using (markers[group * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++) consumed += (before ? OldFactionAdvance(campaigns[group], catalog) : campaigns[group].RequiresFactionContractDeliveryAdvance) ? 1 : 0; }
    }

    private static FactionCampaignWorldSaveData FactionRows(string materialContractId)
    {
        var data = new FactionCampaignWorldSaveData();
        for (int i = 0; i < 100; i++) data.factions.Add(new FactionCampaignStateSaveData { factionId = "faction:qa:" + i,
            completedContractIds = Enumerable.Range(0, 20).Select(n => "contract:completed:" + n).ToList(),
            activeContractId = i == 50 ? materialContractId ?? "" : "" });
        return data;
    }
    private static bool OldFactionAdvance(V20CampaignRuntime campaign, V20StoryContentCatalog catalog) => campaign.CaptureFactions().factions
        .Where(value => value != null).Any(value => FactionContractDeliveryOutbox.HasPending(value) || value.deliveryTerminalCleanupPending
            || (!string.IsNullOrWhiteSpace(value.activeContractId) && catalog.Contracts.Any(contract => contract != null
                && string.Equals(contract.StableId, value.activeContractId, StringComparison.Ordinal) && FactionContractMaterialRules.HasMaterialRequirements(contract))));

    internal static JObject VerifyLookupActual(IObjectResolver container)
    {
        var actual = container.Resolve<ISocietyEventQuery>();
        var actualEvents = actual.ActiveSocietyEvents;
        foreach (var row in actualEvents) CompareLookup(actual, row.instanceId);
        CompareLookup(actual, "qa:missing-event");
        Check(OldDeliveryIds(actual).SequenceEqual(actual.GetGuestRequestDeliveryInstanceIds()), "Actual delivery IDs differ.");
        var delivery = (GuestRequestDeliveryRuntime)container.Resolve<IGuestRequestDeliveryQuery>();
        Check(!delivery.TryGetDelivery("qa:missing-event", out var missing) && missing == null, "Consumer missing lookup changed.");
        bool idleStart = actual.GetGuestRequestDeliveryInstanceIds().Count == 0;
        if (idleStart)
        {
            var campaign = container.Resolve<V20CampaignRuntime>();
            string before = JsonUtility.ToJson(campaign.CaptureSociety());
            delivery.Start();
            Check(before == JsonUtility.ToJson(campaign.CaptureSociety()), "Idle delivery evaluation changed Society state.");
        }

        var rows = LookupRows(); var roots = new DungeonRuntimeAggregateRootStore(); var query = Fixture(rows, roots);
        foreach (string id in new[] { "lookup:0", "lookup:50", "lookup:99", "LOOKUP:50", "missing", "", null }) CompareLookup(query, id);
        Check(OldDeliveryIds(query).SequenceEqual(query.GetGuestRequestDeliveryInstanceIds()), "Controlled delivery IDs differ.");
        Check(query.GetGuestRequestDeliveryInstanceIds().SequenceEqual(new[] { "lookup:50", "lookup:99" }), "Delivery phase membership differs.");
        Check(query.TryGetActiveSocietyEvent("lookup:50", out var selected), "Selected event missing.");
        string expected = JsonUtility.ToJson(selected);
        selected.guestDelivery.sourceStackIds.Add("caller-mutation"); selected.guestDelivery.phase = GuestRequestDeliveryPhase.None;
        Check(query.TryGetActiveSocietyEvent("lookup:50", out var fresh) && JsonUtility.ToJson(fresh) == expected, "Selected snapshot changed its owner.");
        var replacement = JsonUtility.FromJson<V20ActiveEventSaveData>(expected);
        replacement.guestDelivery.phase = GuestRequestDeliveryPhase.Delivering;
        roots.Replace(new SocietyEventAggregateState { Data = new SocietyEventWorldSaveData { activeEvents = new() { replacement } } });
        Check(query.TryGetActiveSocietyEvent("lookup:50", out fresh) && fresh.guestDelivery.phase == GuestRequestDeliveryPhase.Delivering,
            "A subsequent lookup did not read the current owner.");
        roots.Replace(new SocietyEventAggregateState());
        Check(!query.TryGetActiveSocietyEvent("lookup:50", out fresh) && fresh == null && query.GetGuestRequestDeliveryInstanceIds().Count == 0,
            "Removed events remained visible.");
        return new JObject { ["status"] = "PASS_GUEST_EVENT_LOOKUP", ["actualEvents"] = actualEvents.Count,
            ["actualDeliveryIds"] = actual.GetGuestRequestDeliveryInstanceIds().Count, ["actualIdleEvaluationChecked"] = idleStart,
            ["controlledEvents"] = rows.Count, ["lookupCases"] = 7, ["deliveryIds"] = new JArray("lookup:50", "lookup:99"),
            ["detachedSnapshot"] = true, ["freshOwnerLookup"] = true, ["removedEventMissing"] = true,
            ["scope"] = "Single-event/ID queries and actual idle delivery consumer; controlled owner replacement, no physical delivery or whole-world restore certification." };
    }

    internal static Action CreateLookupRawProbe(IObjectResolver container)
    {
        var actual = container.Resolve<ISocietyEventQuery>(); var query = Fixture(LookupRows());
        ISocietyEventQuery[] queries = { actual, query, query, query };
        string[] ids = { null, "lookup:50", "missing", null };
        var markers = LookupMarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        for (int warm = 0; warm < 3; warm++) for (int group = 0; group < queries.Length; group++) { Read(group, true); Read(group, false); }
        return () =>
        {
            for (int group = 0; group < queries.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool before) { using (markers[group * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++) Read(group, before); }
        void Read(int group, bool before)
        {
            if (group == 0 || group == 3) consumed += (before ? OldDeliveryIds(queries[group]) : queries[group].GetGuestRequestDeliveryInstanceIds()).Count;
            else if (before) consumed += OldLookup(queries[group], ids[group]) != null ? 1 : 0;
            else consumed += queries[group].TryGetActiveSocietyEvent(ids[group], out _) ? 1 : 0;
        }
    }

    private static List<V20ActiveEventSaveData> LookupRows()
    {
        var rows = Enumerable.Range(0, 100).Select(i => Occurrence("lookup:" + i, ObservedIncidentResponsePhase.None)).ToList();
        rows[50].guestDelivery.phase = GuestRequestDeliveryPhase.AwaitingVenue;
        rows[99].guestDelivery.phase = GuestRequestDeliveryPhase.RewardPublished;
        return rows;
    }
    private static V20ActiveEventSaveData OldLookup(ISocietyEventQuery query, string id) => query.ActiveSocietyEvents
        .FirstOrDefault(value => value != null && string.Equals(value.instanceId, id, StringComparison.Ordinal));
    private static IReadOnlyList<string> OldDeliveryIds(ISocietyEventQuery query) => query.ActiveSocietyEvents
        .Where(value => value != null && (value.guestDelivery?.phase ?? GuestRequestDeliveryPhase.None) != GuestRequestDeliveryPhase.None)
        .Select(value => value.instanceId).OrderBy(value => value, StringComparer.Ordinal).ToArray();
    private static void CompareLookup(ISocietyEventQuery query, string id)
    {
        var expected = OldLookup(query, id); bool found = query.TryGetActiveSocietyEvent(id, out var actual);
        Check(found == (expected != null) && (found ? JsonUtility.ToJson(actual) == JsonUtility.ToJson(expected) : actual == null),
            "Event lookup differs: " + id);
    }

    internal static JObject VerifyActual(IObjectResolver container)
    {
        var actual = container.Resolve<ISocietyEventQuery>();
        var actualPending = Compare(actual);
        bool idleTickChecked = actualPending.Count == 0;
        if (idleTickChecked)
        {
            var campaign = container.Resolve<V20CampaignRuntime>();
            string before = JsonUtility.ToJson(campaign.CaptureSociety());
            ((V20CampaignApplicationAdapter)container.Resolve<IV20ObservedMealIncidentDiagnostic>()).Tick();
            Check(before == JsonUtility.ToJson(campaign.CaptureSociety()), "Idle response Tick changed Society state.");
        }

        var phases = (ObservedIncidentResponsePhase[])Enum.GetValues(typeof(ObservedIncidentResponsePhase));
        var mixed = phases.Select(phase => Occurrence("phase:" + (int)phase, phase)).Reverse().ToList();
        var notIncident = Occurrence("not-incident", ObservedIncidentResponsePhase.Accepted);
        notIncident.hasObservedMealIncident = false;
        var noResponse = Occurrence("no-response", ObservedIncidentResponsePhase.Accepted);
        noResponse.observedIncidentResponse = null;
        mixed.Add(notIncident); mixed.Add(noResponse);
        var roots = new DungeonRuntimeAggregateRootStore();
        var query = Fixture(mixed, roots);
        var selected = Compare(query);
        Check(selected.Count == 3, "Pending phase membership changed.");
        string expected = JsonUtility.ToJson(new SocietyEventWorldSaveData { activeEvents = selected.ToList() });
        selected[0].observedIncidentResponse.phase = ObservedIncidentResponsePhase.Failed;
        selected[0].participantCharacterIds.Add("caller-mutation");
        Check(expected == JsonUtility.ToJson(new SocietyEventWorldSaveData {
            activeEvents = query.GetPendingObservedIncidentResponses().ToList() }), "Returned snapshot mutated its owner.");

        roots.Replace(new SocietyEventAggregateState());
        Check(Compare(query).Count == 0, "Replaced owner still returned old pending events.");
        roots.Replace(new SocietyEventAggregateState { Data = JsonUtility.FromJson<SocietyEventWorldSaveData>(expected) });
        Check(Compare(query).Count == 3, "JSON fixture replacement lost pending events.");
        var invalid = Fixture(new List<V20ActiveEventSaveData> { null });
        Check(RejectsNull(() => OldPending(invalid)) && RejectsNull(() => invalid.GetPendingObservedIncidentResponses()),
            "Null owner entry stopped failing explicitly.");
        return new JObject { ["status"] = "PASS_INCIDENT_PENDING_QUERY", ["actualActive"] = actual.ActiveSocietyEvents.Count,
            ["actualPending"] = actualPending.Count, ["actualIdleTickChecked"] = idleTickChecked,
            ["phaseCases"] = phases.Length, ["mixedCandidates"] = mixed.Count, ["selected"] = 3,
            ["detachedSnapshot"] = true, ["ownerReplacement"] = true, ["nullEntryRejected"] = true,
            ["scope"] = "Selection query and actual idle Tick; constructed query fixtures, not full-world restoration or pending external operations." };
    }

    internal static Action CreateRawProbe(IObjectResolver container)
    {
        var idle = Enumerable.Range(0, 100).Select(i => Occurrence("idle:" + i, ObservedIncidentResponsePhase.EffectsPublished)).ToList();
        var one = Enumerable.Range(0, 100).Select(i => Occurrence("one:" + i,
            i == 50 ? ObservedIncidentResponsePhase.Accepted : ObservedIncidentResponsePhase.EffectsPublished)).ToList();
        ISocietyEventQuery[] queries = { container.Resolve<ISocietyEventQuery>(), Fixture(idle), Fixture(one) };
        foreach (var query in queries) for (int warm = 0; warm < 3; warm++)
        { consumed += OldPending(query).Count; consumed += query.GetPendingObservedIncidentResponses().Count; }
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        bool reverse = false;
        return () =>
        {
            for (int index = 0; index < queries.Length; index++)
                if (reverse) { Run(index, false); Run(index, true); } else { Run(index, true); Run(index, false); }
            reverse = !reverse;
        };
        void Run(int index, bool before)
        {
            using (markers[index * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
                consumed += (before ? OldPending(queries[index]) : queries[index].GetPendingObservedIncidentResponses()).Count;
        }
    }

    // Previous Tick selection, using the unchanged public full-snapshot getter.
    private static IReadOnlyList<V20ActiveEventSaveData> OldPending(ISocietyEventQuery query) => query.ActiveSocietyEvents
        .Where(value => value?.hasObservedMealIncident == true && value.observedIncidentResponse?.phase is
            ObservedIncidentResponsePhase.Accepted or ObservedIncidentResponsePhase.ExternalOperationStarted or ObservedIncidentResponsePhase.ReceiptCommitted)
        .OrderBy(value => value.instanceId, StringComparer.Ordinal).ToArray();

    private static IReadOnlyList<V20ActiveEventSaveData> Compare(ISocietyEventQuery query)
    {
        var before = OldPending(query); var after = query.GetPendingObservedIncidentResponses();
        Check(before.Count == after.Count && before.Select(JsonUtility.ToJson).SequenceEqual(after.Select(JsonUtility.ToJson)),
            "Selected response snapshots or order differ.");
        return after;
    }

    private static V20SocietyEventRuntime Fixture(List<V20ActiveEventSaveData> events, DungeonRuntimeAggregateRootStore roots = null)
    {
        roots ??= new DungeonRuntimeAggregateRootStore();
        roots.Replace(new SocietyEventAggregateState { Data = new SocietyEventWorldSaveData { activeEvents = events } });
        return new V20SocietyEventRuntime(new V20SocietyEventStateStore(roots, null), null, null, null);
    }
    private static V20ActiveEventSaveData Occurrence(string id, ObservedIncidentResponsePhase phase) => new()
    { instanceId = id, hasObservedMealIncident = true, observedIncidentResponse = new() { phase = phase, operationId = "operation:" + id } };
    private static bool RejectsNull(Action action)
    { try { action(); return false; } catch (ArgumentNullException error) { return error.ParamName == "value"; } }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
