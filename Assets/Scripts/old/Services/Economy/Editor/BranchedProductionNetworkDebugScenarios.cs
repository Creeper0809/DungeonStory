#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class BranchedProductionNetworkDebugScenarios
{
    internal static object VerifyDeliverySelectionForBatch()
    {
        string lookup = VerifyRouteEvaluationLookupForBatch();
        string queries = VerifyRouteQueriesForBatch();
        RunR28ForAutomation();
        VerifyDeliveryTick();
        ProductionConsumerRouteState Route(string id, int priority = 50, int demand = 10,
            int reserved = 0, int weight = 1, float wait = 0f,
            ProductionDistributionStage stage = ProductionDistributionStage.ActiveDemand) => new() {
                policy = new() { consumerId = id, priority = priority, weight = weight, waitingSeconds = wait },
                currentDemand = demand, reservedQuantity = reserved, reservationLimit = demand, stage = stage };
        var aged = Route("aged", 10, 2, wait: 3000f);
        var weighted = Route("weighted", 80, 12, weight: 3);
        var later = Route("later", 100, 100, stage: ProductionDistributionStage.TargetStock);
        var blocked = Route("blocked", 100); blocked.blockedReason = "blocked";
        var disabled = Route("disabled", 100); disabled.policy.enabled = false;
        var satisfied = Route("satisfied", demand: 2, reserved: 2);
        var capped = Route("capped", demand: 5, reserved: 2); capped.reservationLimit = 2;
        var firstTie = Route("tie"); var secondTie = Route("tie");
        var ordinalA = Route("a"); var ordinalZ = Route("z");
        var invalid = new[] { null, new ProductionConsumerRouteState { policy = null }, blocked, disabled, satisfied, capped };
        var mixed = invalid.Concat(new[] { later, aged, weighted }).ToArray();
        RequireR28(ReferenceEquals(ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.StrictPriority, mixed), aged.policy)
            && ReferenceEquals(ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.FixedRatio, mixed), weighted.policy)
            && ReferenceEquals(ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.DemandWeighted, mixed), aged.policy),
            "Delivery mode, waiting priority or earliest stage changed.");
        RequireR28(ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.DemandWeighted, invalid) == null
            && ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.DemandWeighted, null) == null,
            "Invalid/empty candidates prevented the existing warehouse path.");
        var cases = new[] { mixed, mixed.Reverse().ToArray(), invalid, new[] { firstTie, secondTie },
            new[] { ordinalZ, ordinalA }, new[] { later }, new[] { Route("nan", wait: float.NaN), aged } };
        var modes = new[] { ProductionDistributionMode.DemandWeighted, ProductionDistributionMode.StrictPriority,
            ProductionDistributionMode.FixedRatio, (ProductionDistributionMode)99 };
        foreach (var mode in modes)
            foreach (var candidates in cases)
                RequireR28(ReferenceEquals(PreviousSelect(mode, candidates), ProductionDistributionPlanner.SelectNext(mode, candidates)),
                    "Delivery comparator changed a stage, score, float or stable tie boundary.");
        RequireR28(ReferenceEquals(ProductionDistributionPlanner.SelectNext(ProductionDistributionMode.DemandWeighted,
            new[] { firstTie, secondTie }), firstTie.policy), "Equal delivery keys lost their first candidate.");

        var measured = Enumerable.Range(0, 178).Select(i => Route("route:" + i.ToString("D3"),
            priority: i % 101, demand: 4 + i % 13, reserved: i % 3, weight: 1 + i % 10,
            stage: (ProductionDistributionStage)(i % 3))).ToArray();
        for (int i = 0; i < measured.Length; i++) if (i % 5 != 0) measured[i].blockedReason = "inactive-consumer";
        long consumed = 0;
        double Sample(bool current)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int repeat = 0; repeat < 128; repeat++)
                for (int i = 0; i < 3; i++)
                {
                    var selected = current ? ProductionDistributionPlanner.SelectNext(modes[i], measured) : PreviousSelect(modes[i], measured);
                    consumed += selected.consumerId.Length;
                }
            return watch.Elapsed.TotalMilliseconds;
        }
        for (int i = 0; i < 3; i++) { Sample(false); Sample(true); }
        var pairs = new List<object>();
        for (int i = 0; i < 6; i++)
        {
            double before, current;
            if (i % 2 == 0) { before = Sample(false); current = Sample(true); }
            else { current = Sample(true); before = Sample(false); }
            pairs.Add(new { beforeMs = before, currentMs = current });
        }
        RequireR28(consumed == 18L * 128L * 3L * "route:000".Length, "Selection benchmark output was not consumed.");
        return new { passed = true, lookup, queries, candidates = measured.Length, selectionsPerSample = 384,
            pairs, consumed, scope = "Planner CPU-only controlled178-candidate mix; actual Tick destination/quantity/failure/warehouse, retained candidate buffers, public UI blocked states and existing R28 waiting/restore. Allocation not measured." };
    }

    private static ProductionConsumerRoutePolicy PreviousSelect(ProductionDistributionMode mode,
        IEnumerable<ProductionConsumerRouteState> routes)
    {
        var candidates = routes.Where(r => r?.policy != null && r.policy.enabled && string.IsNullOrWhiteSpace(r.blockedReason)
            && r.currentDemand > r.reservedQuantity && (r.reservationLimit <= 0 || r.reservedQuantity < r.reservationLimit)).ToArray();
        if (candidates.Length == 0) return null;
        var stage = (ProductionDistributionStage)candidates.Min(r => (int)r.stage);
        candidates = candidates.Where(r => r.stage == stage).ToArray();
        float Age(ProductionConsumerRoutePolicy p) => Mathf.Clamp(p.priority, 0, 100) + Mathf.Max(0f, p.waitingSeconds) / 30f;
        IOrderedEnumerable<ProductionConsumerRouteState> ordered = mode switch {
            ProductionDistributionMode.StrictPriority => candidates.OrderByDescending(r => Age(r.policy)).ThenByDescending(r => r.currentDemand - r.reservedQuantity),
            ProductionDistributionMode.FixedRatio => candidates.OrderBy(r => (r.reservedQuantity + 1f) / Mathf.Max(1, r.policy.weight)).ThenByDescending(r => Age(r.policy)),
            _ => candidates.OrderByDescending(r => Age(r.policy) * 100f + (r.currentDemand - r.reservedQuantity) * Mathf.Max(1, r.policy.weight)) };
        return ordered.ThenBy(r => r.policy.consumerId, StringComparer.Ordinal).First().policy;
    }

    private static void VerifyDeliveryTick()
    {
        var recipe = ScriptableObject.CreateInstance<ProductionRecipeSO>();
        try
        {
            recipe.Configure("delivery:recipe", "Delivery fixture", "", "delivery:facility", BuiltInWorkTypeIds.Craft.Value,
                "", 1f, Array.Empty<ItemAmountDefinition>(), new[] {
                    new ProductionOutputDefinition("output:main", ProductionOutputRole.Main, "delivery:item", 3) });
            var roots = new DungeonRuntimeAggregateRootStore(); var store = new ProductionAggregateStateStore(roots);
            var bill = ProductionBillRecord.Create(new ProductionBillId("delivery:bill"), recipe.RecipeId,
                new BuildingInstanceId("delivery:facility"), ProductionOrderMode.RepeatForever, 0, 0, ProductionBatchStage.None, "delivery:materials");
            var links = new[] { "b", "blocked", "a" }.Select(id => new ProductionConsumerLink {
                consumerId = "delivery:" + id, kind = ProductionConsumerKind.RecipeInput }).ToArray();
            foreach (var link in links) bill.AddRoute(new ProductionConsumerRoutePolicy {
                consumerId = link.consumerId, priority = link.consumerId == "delivery:b" ? 80 : 10 });
            new ProductionAggregateStateSession(roots).AddBill(bill);
            var provider = new R28DemandProvider { TargetsByConsumer = links.ToDictionary(l => l.consumerId, l => new[] {
                new ProductionConsumerDemandTarget { RuntimeConsumerId = l.consumerId, DestinationId = l.consumerId + ":input",
                    DemandQuantity = l.consumerId == "delivery:b" ? 2 : 4, ReservationLimit = 4,
                    BlockedReason = l.consumerId == "delivery:blocked" ? "blocked" : "" } }) };
            var facility = new ProductionFacilityHandle(new object(), bill.buildingInstanceId, new Vector2Int(2, 3),
                false, "", false, default, "delivery:definition", "", 2);
            int buffered = 3; bool fail = false; var routed = new List<(string Destination, int Amount)>();
            var bridge = R28CallProxy.Create<IProductionAssemblyBridge>((method, args) => {
                switch (method.Name)
                {
                    case "get_Facilities": return new[] { facility };
                    case nameof(IProductionAssemblyBridge.TryClassifyPhysicalOutputs): args[1] = ProductionOutputCapabilityRoute.None; return false;
                    case nameof(IProductionAssemblyBridge.CountBufferedOutput): return buffered;
                    case nameof(IProductionAssemblyBridge.HasCompatibleWarehouse): return true;
                    case nameof(IProductionAssemblyBridge.TryRouteBufferedOutput):
                        routed.Add(((string)args[4], (int)args[2])); args[5] = fail ? 0 : (int)args[2]; args[6] = DomainFailure.None;
                        if (!fail) buffered -= (int)args[2]; return !fail;
                    default: throw new NotSupportedException(method.Name);
                }
            });
            var runtime = new ProductionDistributionRuntime(store,
                R28CallProxy.Create<IResourceEconomyContentCatalog>((method, args) => {
                    if (method.Name == nameof(IResourceEconomyContentCatalog.TryGetRecipe)) { args[1] = recipe; return true; }
                    throw new NotSupportedException(method.Name); }),
                R28CallProxy.Create<IProductionDependencyCatalog>((method, _) => method.Name == nameof(IProductionDependencyCatalog.GetConsumers)
                    ? links : throw new NotSupportedException(method.Name)), new[] { provider }, bridge,
                R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(), R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(),
                R28CallProxy.Create<IGameClock>((method, _) => method.Name switch { "get_DeltaTime" => 0.25f, "get_IsPaused" => false,
                    _ => throw new NotSupportedException(method.Name) }));
            runtime.Tick();
            RequireR28(routed.Count == 1 && routed[0] == ("delivery:b:input", 2) && buffered == 1,
                "Selected delivery retained another candidate's buffer or changed quantity.");
            provider.TargetsByConsumer["delivery:b"][0].BlockedReason = "now-blocked";
            buffered = 3; routed.Clear(); runtime.Tick();
            RequireR28(routed.Count == 1 && routed[0] == ("delivery:a:input", 3) && buffered == 0,
                "The next live candidate did not receive delivery after rejection.");
            buffered = 3; routed.Clear(); fail = true; runtime.Tick();
            RequireR28(routed.Count == 1 && routed[0].Destination == "delivery:a:input" && buffered == 3,
                "Failed delivery changed stock or silently routed to the warehouse.");
            fail = false; routed.Clear(); provider.TargetsByConsumer["delivery:a"][0].BlockedReason = "now-blocked";
            runtime.Tick();
            RequireR28(routed.Count == 1 && routed[0] == (string.Empty, 3) && buffered == 0,
                "All rejected candidates lost the existing warehouse route.");
            RequireR28(runtime.GetRouteStates(bill.billId).All(s => !string.IsNullOrWhiteSpace(s.blockedReason))
                && bill.routePolicies.Count == 3, "Candidate filtering hid public UI blocked states or removed policies.");
        }
        finally { UnityEngine.Object.DestroyImmediate(recipe); }
    }

    internal static object VerifyPolicyIdentityReadsForBatch(IReadOnlyList<IProductionConsumerDemandProvider> actualProviders)
    {
        RunR28ForAutomation();
        var content = new ResourceGameContentCatalog(new UnityGameContentRootLoader());
        var catalog = new ResourceEconomyContentCatalog(content);
        var index = new ResourceUsageIndex(catalog, R28CallProxy.Create<IWorldItemStackRuntime>(),
            new ResourceCombatEquipmentCatalog(content), content);
        string[] recipeIds = { "recipe:sawmill-lumber", "recipe:milling-flour" };
        var recipes = recipeIds.Select(id => catalog.TryGetRecipe(id, out var recipe) ? recipe
            : throw new InvalidOperationException("Policy measurement recipe missing: " + id)).ToArray();
        string[] itemIds = recipes.SelectMany(r => r.Outputs).Where(o => o != null)
            .Select(o => o.ItemId).Distinct(StringComparer.Ordinal).ToArray();
        foreach (string itemId in itemIds)
        {
            var links = index.GetConsumers(itemId);
            var identities = index.GetConsumerIdentities(" " + itemId + " ");
            RequireR28(links.Count == identities.Count && links.Select((link, i) =>
                link.consumerId == identities[i].ConsumerId && link.kind == identities[i].Kind
                && link.IsRealConsumer == identities[i].IsRealConsumer).All(equal => equal),
                "Consumer identity values/order changed.");
            if (links.Count == 0) continue;
            string prior = identities[0].ConsumerId;
            links[0].consumerId = "caller:changed";
            RequireR28(identities[0].ConsumerId == prior && index.GetConsumers(itemId)[0].consumerId == prior,
                "A detached definition changed immutable identities.");
            bool immutable = false;
            try { ((IList<ProductionConsumerIdentity>)identities)[0] = default; }
            catch (NotSupportedException) { immutable = true; }
            RequireR28(immutable, "Consumer identities exposed a writable array.");
        }
        RequireR28(index.GetConsumerIdentities(null).Count == 0
            && index.GetConsumerIdentities("missing:item").Count == 0, "Unknown identity query was not empty.");

        var provider = new R28DemandProvider();
        ProductionDistributionRuntime Runtime(IProductionDependencyCatalog dependencies,
            IReadOnlyList<IProductionConsumerDemandProvider> selectedProviders = null) => new(
            new ProductionAggregateStateStore(new DungeonRuntimeAggregateRootStore()), catalog, dependencies,
            selectedProviders ?? new[] { provider }, R28CallProxy.Create<IProductionAssemblyBridge>(),
            R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
            R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(), R28CallProxy.Create<IGameClock>());
        EnsurePolicy Bind(ProductionDistributionRuntime runtime) => (EnsurePolicy)typeof(ProductionDistributionRuntime)
            .GetMethod("EnsurePolicies", BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate(typeof(EnsurePolicy), runtime);
        var ensure = Bind(Runtime(index));
        var legacy = Bind(Runtime(R28CallProxy.Create<IProductionDependencyCatalog>((method, args) =>
            method.Name == nameof(IProductionDependencyCatalog.GetConsumers) ? index.GetConsumers((string)args[0])
                : throw new NotSupportedException(method.Name))));
        ProductionBillRecord Bill(string id, ProductionRecipeSO recipe) => ProductionBillRecord.Create(
            new ProductionBillId(id), recipe.RecipeId, new BuildingInstanceId("policy:facility"),
            ProductionOrderMode.RepeatForever, 0, 0, ProductionBatchStage.None, "policy:materials");
        var first = Bill("policy:native", recipes[0]); var compatible = Bill("policy:legacy", recipes[0]);
        foreach (var bill in new[] { first, compatible })
            bill.ReplaceDistributionPolicy(ProductionDistributionMode.FixedRatio,
                new[] { new ProductionConsumerRoutePolicy { consumerId = "saved:missing", priority = 83, weight = 7 }, null });
        var cache = new Dictionary<string, IReadOnlyList<ProductionConsumerLink>>(StringComparer.Ordinal);
        RequireR28(ensure(first, recipes[0], cache) && legacy(compatible, recipes[0], cache), "Initial policy sync did not report a change.");
        string Policies(ProductionBillRecord bill) => string.Join("|", bill.routePolicies.Select(p => JsonUtility.ToJson(p)));
        RequireR28(Policies(first) == Policies(compatible) && first.routePolicies[0].priority == 83
            && first.routePolicies[0].weight == 7, "Native and legacy policies or saved settings differed.");
        string stable = Policies(first);
        RequireR28(!ensure(first, recipes[0], cache) && stable == Policies(first), "Unchanged policies were rewritten.");
        provider.Enabled = false;
        RequireR28(!ensure(first, recipes[0], cache) && stable == Policies(first)
            && !ensure(Bill("policy:unsupported", recipes[0]), recipes[0], cache), "Dynamic support removed saved policies or added unsupported ones.");
        provider.Enabled = true;

        var measuredRuntime = Runtime(index, actualProviders);
        var measuredEnsure = Bind(measuredRuntime);
        var bills = Enumerable.Range(0, 6).Select(i => Bill("policy:measure:" + i, recipes[i / 3])).ToArray();
        foreach (var bill in bills) measuredEnsure(bill, recipes[bill.recipeId == recipeIds[0] ? 0 : 1], cache);
        long consumed = 0;
        void Before(ProductionBillRecord bill, ProductionRecipeSO recipe,
            Dictionary<string, IReadOnlyList<ProductionConsumerLink>> linksByItem)
        {
            var supportedKinds = new Dictionary<ProductionConsumerKind, bool>();
            var authored = new HashSet<string>(StringComparer.Ordinal);
            foreach (var output in recipe.Outputs)
            {
                if (output == null) continue;
                if (!linksByItem.TryGetValue(output.ItemId, out var links))
                    linksByItem.Add(output.ItemId, links = index.GetConsumers(output.ItemId));
                foreach (var link in links)
                {
                    if (link == null || !link.IsRealConsumer) continue;
                    if (!supportedKinds.TryGetValue(link.kind, out bool supported))
                        supportedKinds.Add(link.kind, supported = measuredRuntime.SupportsConsumerKind(link.kind));
                    if (supported) authored.Add(link.consumerId);
                }
            }
            bill.RemoveRoutes(policy => policy == null);
            var existing = bill.routePolicies.Select(p => p.consumerId).ToHashSet(StringComparer.Ordinal);
            foreach (string id in authored.OrderBy(id => id, StringComparer.Ordinal))
                if (existing.Add(id)) bill.AddRoute(new ProductionConsumerRoutePolicy { consumerId = id, priority = 50, weight = 1 });
        }
        double Sample(bool current)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int repeat = 0; repeat < 16; repeat++)
            {
                var tickLinks = new Dictionary<string, IReadOnlyList<ProductionConsumerLink>>(StringComparer.Ordinal);
                for (int i = 0; i < bills.Length; i++)
                {
                    if (current) measuredEnsure(bills[i], recipes[i / 3], tickLinks); else Before(bills[i], recipes[i / 3], tickLinks);
                    consumed += bills[i].routePolicies.Count;
                }
            }
            return watch.Elapsed.TotalMilliseconds;
        }
        for (int i = 0; i < 3; i++) { Sample(false); Sample(true); }
        var pairs = new List<object>();
        for (int i = 0; i < 6; i++)
        {
            double before, current;
            if (i % 2 == 0) { before = Sample(false); current = Sample(true); }
            else { current = Sample(true); before = Sample(false); }
            pairs.Add(new { beforeMs = before, currentMs = current });
        }
        RequireR28(consumed == 18L * 16L * bills.Sum(b => b.routePolicies.Count), "Measured policy counts changed.");
        VerifyConstructionDemandRead();
        return new { passed = true, recipes = recipeIds, bills = bills.Length, passesPerSample = 16,
            policyCounts = bills.Select(b => b.routePolicies.Count).ToArray(), pairs, consumed,
            scope = "Actual catalog identity/order/detached definitions, native/legacy sync, saved policies and dynamic support; existing R28 waiting/restore/UI checks and empty/live construction demand. CPU-only policy microbenchmark; allocation not measured." };
    }

    private delegate bool EnsurePolicy(ProductionBillRecord bill, ProductionRecipeSO recipe,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> links);

    internal static string VerifyDemandCollectionForBatch()
    {
        VerifyConstructionDemandRead();
        var parse = typeof(ProductionConstructionConsumerDemandProvider).GetMethod("TryParseBuildingId",
            BindingFlags.Static | BindingFlags.NonPublic);
        foreach (string id in new[] { "construction:9", " construction: +9 ", "construction:-1",
            "construction:2147483648", "construction:x", "wrong:9", "construction:" })
        {
            string value = id.Trim(); int expectedId = -1;
            bool expected = value.StartsWith("construction:", StringComparison.Ordinal)
                && int.TryParse(value.Substring("construction:".Length), out expectedId) && expectedId >= 0;
            object[] args = { id, 0 };
            RequireR28((bool)parse.Invoke(null, args) == expected && (int)args[1] == expectedId,
                "Construction consumer ID parsing changed: " + id);
        }
        var recipe = ScriptableObject.CreateInstance<ProductionRecipeSO>();
        try
        {
            void Configure(params ItemAmountDefinition[] inputs) => recipe.Configure("demand:recipe", "Demand fixture",
                "", "demand:facility", BuiltInWorkTypeIds.Craft.Value, "", 1f, inputs,
                Array.Empty<ProductionOutputDefinition>());
            Configure(new ItemAmountDefinition("demand:wood", 2), new ItemAmountDefinition("demand:wood", 1));
            var roots = new DungeonRuntimeAggregateRootStore(); var store = new ProductionAggregateStateStore(roots);
            var session = new ProductionAggregateStateSession(roots);
            var provider = new ProductionRecipeConsumerDemandProvider(store,
                R28CallProxy.Create<IResourceEconomyContentCatalog>((method, args) => {
                    if (method.Name != nameof(IResourceEconomyContentCatalog.TryGetRecipe)) throw new NotSupportedException(method.Name);
                    args[1] = recipe; return true;
                }),
                R28CallProxy.Create<IBuildingWorldQuery>((method, _) => method.Name == "get_Buildings"
                    ? Array.Empty<BuildableObject>() : throw new NotSupportedException(method.Name)),
                R28CallProxy.Create<IProductionItemGateway>((method, _) => method.Name == nameof(IProductionItemGateway.CountPending)
                    ? 1 : throw new NotSupportedException(method.Name)),
                R28CallProxy.Create<IProductionOutputPlanningService>(), R28CallProxy.Create<IProductionPreparedOutputExecutionPort>(),
                R28CallProxy.Create<IProductionOutputBufferGateway>(), R28CallProxy.Create<IProductionAssemblyBridge>());
            var context = new ProductionConsumerDemandContext("demand:wood", new ProductionConsumerLink {
                consumerId = recipe.RecipeId, kind = ProductionConsumerKind.RecipeInput });
            var targets = new List<ProductionConsumerDemandTarget>();
            provider.Collect(context, targets);
            RequireR28(targets.Count == 0, "No active recipe bills produced demand.");
            ProductionBillRecord Add(string id, string recipeId, int remaining)
            {
                var bill = ProductionBillRecord.Create(new ProductionBillId(id), recipeId,
                    new BuildingInstanceId("building:demand:missing"), ProductionOrderMode.RepeatCount,
                    remaining, 0, ProductionBatchStage.None, id + ":input");
                session.AddBill(bill); return bill;
            }
            var z = Add("demand:z", recipe.RecipeId, 2); var a = Add("demand:a", recipe.RecipeId, 2);
            Add("demand:finished", recipe.RecipeId, 0); Add("demand:other", "demand:other-recipe", 2);
            provider.Collect(context, targets);
            RequireR28(targets.Select(t => t.RuntimeConsumerId).SequenceEqual(new[] { a.billId.Value, z.billId.Value })
                && targets.All(t => t.DemandQuantity == 3 && t.ReservedQuantity == 1
                    && t.ReservationLimit == 3 && t.BlockedReason == "consumer-facility-missing"),
                "Active recipe demand, ordering, completed filtering or failure changed.");
            z.SetSuspended(true); targets.Clear(); provider.Collect(context, targets);
            RequireR28(targets.Count == 1 && targets[0].RuntimeConsumerId == a.billId.Value, "Suspended demand remained active.");
            a.SetSuspended(true); provider.Collect(context, targets);
            RequireR28(targets.Count == 1, "Inactive query erased caller-owned demand.");
            a.SetSuspended(false); targets.Clear(); provider.Collect(context, targets);
            RequireR28(targets.Count == 1 && targets[0].RuntimeConsumerId == a.billId.Value, "Resumed demand stayed cached inactive.");
            Configure(new ItemAmountDefinition("demand:wood", int.MaxValue), new ItemAmountDefinition("demand:wood", 1));
            bool overflow = false;
            try { provider.Collect(context, targets); } catch (OverflowException) { overflow = true; }
            RequireR28(overflow, "Input aggregation lost its checked overflow boundary.");
            return "DEMAND_COLLECTION_PASS; empty/live/suspended/resumed/completed/other-recipe; ordering, quantity, failure, append, overflow and construction parse";
        }
        finally { UnityEngine.Object.DestroyImmediate(recipe); }
    }

    private static void VerifyConstructionDemandRead()
    {
        IReadOnlyList<WorkOrderProgressState> orders = Array.Empty<WorkOrderProgressState>();
        var provider = new ProductionConstructionConsumerDemandProvider(
            R28CallProxy.Create<IWorkOrderQuery>((method, _) => method.Name == nameof(IWorkOrderQuery.GetActiveOrdersForBuildingDefinition)
                ? orders : throw new NotSupportedException(method.Name)),
            R28CallProxy.Create<IProductionItemGateway>((method, _) => method.Name switch {
                nameof(IProductionItemGateway.CountPending) => 0,
                nameof(IProductionItemGateway.CountAvailableStock) => 10,
                _ => throw new NotSupportedException(method.Name) }),
            R28CallProxy.Create<IProductionOutputBufferGateway>((method, _) => method.Name == nameof(IProductionOutputBufferGateway.CountBufferedOutput)
                ? 0 : throw new NotSupportedException(method.Name)));
        var context = new ProductionConsumerDemandContext("material:wood", new ProductionConsumerLink {
            consumerId = "construction:9", kind = ProductionConsumerKind.ConstructionMaterial });
        var targets = new List<ProductionConsumerDemandTarget>();
        provider.Collect(context, targets);
        RequireR28(targets.Count == 0, "Empty construction orders produced demand.");
        orders = new[] { "order:z", "order:a" }.Select(id => new WorkOrderProgressState {
            WorkOrderId = id, TargetBuildingId = 9, MaterialDestinationId = id + ":input",
            ItemMaterialRequirements = new Dictionary<string, int> { ["material:wood"] = 2, ["material:stone"] = 1 }
        }).ToArray();
        provider.Collect(context, targets);
        RequireR28(targets.Select(t => t.RuntimeConsumerId).SequenceEqual(new[] { "order:a", "order:z" })
            && targets.All(t => t.DemandQuantity == 2 && t.ReservedQuantity == 0 && string.IsNullOrEmpty(t.BlockedReason)),
            "Live construction demand/order changed after the empty query.");
        orders = Array.Empty<WorkOrderProgressState>(); provider.Collect(context, targets);
        RequireR28(targets.Count == 2, "Empty construction query erased caller-owned results.");
    }

    internal static string VerifyRouteEvaluationLookupForBatch()
    {
        var state = new ProductionAggregateStateStore(new DungeonRuntimeAggregateRootStore());
        var bill = ProductionBillRecord.Create(new ProductionBillId("lookup:bill"), "lookup:recipe",
            new BuildingInstanceId("lookup:source"), ProductionOrderMode.RepeatForever,
            0, 0, ProductionBatchStage.None, "lookup:materials");
        foreach (string id in new[] { "lookup:b", "lookup:a", "lookup:missing" })
            bill.AddRoute(new ProductionConsumerRoutePolicy { consumerId = id, enabled = true });
        ProductionConsumerLink Link(string id) => new() {
            consumerId = id, kind = ProductionConsumerKind.RecipeInput };
        ProductionConsumerLink[] links = { Link("lookup:a"), Link("lookup:b") };
        var provider = new R28DemandProvider();
        var runtime = new ProductionDistributionRuntime(state,
            R28CallProxy.Create<IResourceEconomyContentCatalog>(),
            R28CallProxy.Create<IProductionDependencyCatalog>((method, _) =>
                method.Name == nameof(IProductionDependencyCatalog.GetConsumers) ? links
                    : throw new NotSupportedException(method.Name)),
            new[] { provider }, R28CallProxy.Create<IProductionAssemblyBridge>(),
            R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
            R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(), R28CallProxy.Create<IGameClock>());
        MethodInfo evaluate = typeof(ProductionDistributionRuntime).GetMethod(
            "BuildEvaluations", BindingFlags.Instance | BindingFlags.NonPublic);
        ProductionConsumerRouteState[] Read() => ((System.Collections.IEnumerable)evaluate.Invoke(
                runtime, new object[] { bill, "lookup:item", null })).Cast<object>()
            .Select(value => (ProductionConsumerRouteState)value.GetType().GetProperty("State").GetValue(value))
            .ToArray();
        var first = Read();
        RequireR28(first.Length == 2 && first[0].policy.consumerId == "lookup:b"
            && first[1].policy.consumerId == "lookup:a" && first.All(value => value.currentDemand == 2
                && value.reservedQuantity == 0 && string.IsNullOrEmpty(value.blockedReason))
            && bill.routePolicies.Count == 3,
            "Consumer index changed policy order, usable demand or a saved missing policy.");
        links = new[] { Link("lookup:a") };
        var changed = Read();
        RequireR28(changed.Length == 1 && changed[0].policy.consumerId == "lookup:a",
            "Consumer index reused an old dependency set between evaluations.");
        provider.Enabled = false;
        var unsupported = Read();
        RequireR28(unsupported.Length == 0
            && bill.routePolicies.Count == 3,
            "Delivery candidates retained a rejected provider or discarded saved policy.");
        provider.Enabled = true;
        bill.RemoveRoutes(policy => policy.consumerId != "lookup:a");
        var single = Read();
        RequireR28(single.Length == 1 && single[0].currentDemand == 2,
            "A single route changed demand evaluation.");
        bill.RemoveRoutes(_ => true);
        RequireR28(Read().Length == 0, "An empty policy set produced a route.");
        return "PRODUCTION_ROUTE_LOOKUP_PASS checks=5; policyOrder/demand/missingSaved/liveDependencies/providerRejection/single/empty=true; controlled evaluation; actual delivery separate";
    }

    internal static string VerifyRouteQueriesForBatch()
    {
        var recipe = ScriptableObject.CreateInstance<ProductionRecipeSO>();
        try
        {
            recipe.Configure("lookup:recipe", "Route query fixture", "", "lookup:facility",
                BuiltInWorkTypeIds.Craft.Value, "", 1f, Array.Empty<ItemAmountDefinition>(), new[] {
                    new ProductionOutputDefinition("output:main", ProductionOutputRole.Main, "lookup:a", 1),
                    new ProductionOutputDefinition("output:byproduct", ProductionOutputRole.Byproduct, "lookup:b", 1) });
            var roots = new DungeonRuntimeAggregateRootStore();
            var state = new ProductionAggregateStateStore(roots);
            var bill = ProductionBillRecord.Create(new ProductionBillId("lookup:query"), recipe.RecipeId,
                new BuildingInstanceId("lookup:source"), ProductionOrderMode.RepeatForever,
                0, 0, ProductionBatchStage.None, "lookup:materials");
            new ProductionAggregateStateSession(roots).AddBill(bill);
            ProductionConsumerLink Link(string id) => new() {
                consumerId = id, kind = ProductionConsumerKind.RecipeInput };
            var links = new Dictionary<string, ProductionConsumerLink[]> {
                ["lookup:a"] = new[] { Link("lookup:b"), Link("lookup:a") },
                ["lookup:b"] = new[] { Link("lookup:a") } };
            ProductionConsumerDemandTarget Target(int demand, int reserved) => new() {
                RuntimeConsumerId = "lookup:target", DestinationId = "lookup:destination",
                DemandQuantity = demand, ReservedQuantity = reserved, ReservationLimit = demand };
            var provider = new R28DemandProvider { TargetsByItem = new() {
                ["lookup:a"] = new[] { Target(3, 1) }, ["lookup:b"] = new[] { Target(4, 0) } } };
            var runtime = new ProductionDistributionRuntime(state,
                R28CallProxy.Create<IResourceEconomyContentCatalog>((method, args) => {
                    if (method.Name != nameof(IResourceEconomyContentCatalog.TryGetRecipe)) throw new NotSupportedException(method.Name);
                    args[1] = recipe; return true;
                }), R28CallProxy.Create<IProductionDependencyCatalog>((method, args) =>
                    method.Name == nameof(IProductionDependencyCatalog.GetConsumers) ? links[(string)args[0]]
                        : throw new NotSupportedException(method.Name)),
                new[] { provider }, R28CallProxy.Create<IProductionAssemblyBridge>(),
                R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
                R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(), R28CallProxy.Create<IGameClock>());
            foreach (string id in new[] { "lookup:b", "lookup:a", "lookup:missing" })
                bill.AddRoute(new ProductionConsumerRoutePolicy { consumerId = id, enabled = true });
            var saved = runtime.GetRouteStates(bill.billId);
            RequireR28(saved.Select(value => value.policy.consumerId).SequenceEqual(
                    new[] { "lookup:b", "lookup:a", "lookup:missing" })
                && saved[0].currentDemand == 3 && saved[0].reservedQuantity == 1
                && saved[1].currentDemand == 7 && saved[1].reservedQuantity == 1
                && saved[2].blockedReason == "consumer-definition-unavailable" && bill.routePolicies.Count == 3,
                "Indexed route query changed saved order, combined demand, reservations or missing-policy reporting.");
            bill.RemoveRoutes(_ => true);
            RequireR28(runtime.GetRouteStates(bill.billId).Select(value => value.policy.consumerId)
                .SequenceEqual(new[] { "lookup:b", "lookup:a" }) && bill.routePolicies.Count == 0,
                "Default query policies changed first-link order or mutated saved policies.");
            provider.Enabled = false;
            RequireR28(runtime.GetRouteStates(bill.billId).Count == 0,
                "Default policies retained a provider's revoked support.");
            provider.Enabled = true;
            links["lookup:a"] = new[] { Link("lookup:a") };
            RequireR28(runtime.GetRouteStates(bill.billId).Single().currentDemand == 7,
                "A later route query retained old dependency links or provider support.");
            return "PRODUCTION_ROUTE_QUERY_PASS checks=4; multipleOutputs/order/demand/reservations/missingSaved/defaultPolicies/liveSupport/liveDependencies=true";
        }
        finally { UnityEngine.Object.DestroyImmediate(recipe); }
    }

    public static void VerifyConsumerSupportForBatch()
    {
        ProductionDistributionRuntime Create(IReadOnlyList<IProductionConsumerDemandProvider> providers) => new(
            new ProductionAggregateStateStore(new DungeonRuntimeAggregateRootStore()),
            R28CallProxy.Create<IResourceEconomyContentCatalog>(),
            R28CallProxy.Create<IProductionDependencyCatalog>(), providers,
            R28CallProxy.Create<IProductionAssemblyBridge>(),
            R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
            R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(),
            R28CallProxy.Create<IGameClock>());
        var first = new R28DemandProvider { Enabled = false };
        var last = new R28DemandProvider { Enabled = true };
        var runtime = Create(new IProductionConsumerDemandProvider[] { null, first, last });
        var missing = Enum.GetValues(typeof(ProductionConsumerKind)).Cast<ProductionConsumerKind>()
            .First(kind => kind != ProductionConsumerKind.RecipeInput);
        bool lateMatch = runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput);
        bool missingRejected = !runtime.SupportsConsumerKind(missing);
        last.Enabled = false;
        bool changeObserved = !runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput);
        first.Enabled = true;
        bool firstMatch = runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput);
        bool emptyRejected = !Create(Array.Empty<IProductionConsumerDemandProvider>())
            .SupportsConsumerKind(ProductionConsumerKind.RecipeInput);
        bool nullRejected = !Create(new IProductionConsumerDemandProvider[] { null })
            .SupportsConsumerKind(ProductionConsumerKind.RecipeInput);
        int Query(int iterations)
        {
            int matched = 0;
            for (int i = 0; i < iterations; i++)
            {
                if (runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput)) matched++;
                if (runtime.SupportsConsumerKind(missing)) matched++;
            }
            return matched;
        }
        long calibrationBefore = GC.GetAllocatedBytesForCurrentThread();
        byte[] calibration = new byte[131072];
        long calibrationDelta = GC.GetAllocatedBytesForCurrentThread() - calibrationBefore;
        GC.KeepAlive(calibration);
        bool threadCounterValid = calibrationDelta >= calibration.Length;
        var workOrderQuery = WorkAmountDebugScenarios.VerifyBuildingDefinitionQueryForAutomation(
            threadCounterValid, query => {
                var provider = new ProductionConstructionConsumerDemandProvider(query,
                    R28CallProxy.Create<IProductionItemGateway>((method, _) =>
                        method.Name == nameof(IProductionItemGateway.CountPending) ? 0
                            : throw new NotSupportedException("Unexpected production query: " + method.Name)),
                    R28CallProxy.Create<IProductionOutputBufferGateway>());
                var targets = new List<ProductionConsumerDemandTarget>();
                provider.Collect(new ProductionConsumerDemandContext("resource:stone", new ProductionConsumerLink {
                    consumerId = "construction:91003", kind = ProductionConsumerKind.ConstructionMaterial }), targets);
                return targets.Select(t => t.RuntimeConsumerId).SequenceEqual(new[] { "work:a", "work:z" })
                    && targets.All(t => t.DemandQuantity == 2 && t.ReservedQuantity == 0 && t.BlockedReason == "");
            });
        const int iterations = 10000;
        Query(1024);
        long[] bytes = new long[7];
        double[] milliseconds = new double[bytes.Length];
        bool consumed = true;
        for (int sample = 0; sample < bytes.Length; sample++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            int matched = Query(iterations);
            milliseconds[sample] = (System.Diagnostics.Stopwatch.GetTimestamp() - started)
                * 1000d / System.Diagnostics.Stopwatch.Frequency;
            bytes[sample] = threadCounterValid ? GC.GetAllocatedBytesForCurrentThread() - before : -1;
            consumed &= matched == iterations;
        }
        bool passed = lateMatch && missingRejected && changeObserved && firstMatch && emptyRejected
            && nullRejected && consumed && first.CollectCalls == 0 && last.CollectCalls == 0
            && workOrderQuery.Value<bool>("passed");
        var result = new Newtonsoft.Json.Linq.JObject
        {
            ["passed"] = passed, ["workOrderBuildingQuery"] = workOrderQuery, ["lateMatch"] = lateMatch, ["missingRejected"] = missingRejected,
            ["changeObserved"] = changeObserved, ["firstMatch"] = firstMatch,
            ["emptyRejected"] = emptyRejected, ["nullRejected"] = nullRejected,
            ["queriesPerSample"] = iterations * 2,
            ["threadAllocationCounterValid"] = threadCounterValid,
            ["knownArrayCalibrationDelta"] = calibrationDelta,
            ["allocatedBytes"] = new Newtonsoft.Json.Linq.JArray(bytes),
            ["milliseconds"] = new Newtonsoft.Json.Linq.JArray(milliseconds),
            ["runtime"] = Application.unityVersion, ["processor"] = SystemInfo.processorType,
            ["scope"] = "Public support lookup, live provider Supports changes, null/empty/missing. Warm thread allocation and consumed results; no global FPS claim."
        };
        Debug.Log("PRODUCTION_CONSUMER_SUPPORT_RESULT=" + result.ToString(Newtonsoft.Json.Formatting.None));
        if (!passed) throw new InvalidOperationException("Production consumer support lookup regression failed.");
    }

    public static void RunR28ForAutomation()
    {
        ResourceGameContentCatalog content = new(new UnityGameContentRootLoader());
        ResourceEconomyContentCatalog catalog = new(content);
        BuildingSO[] buildings = new[] { 1000, 9810, 9811, 9812, 1037, 1607 }
            .Select(id => content.GetAll<BuildingSO>().Single(building => building.id == id))
            .ToArray();
        string[] before = buildings.Select(building => EditorJsonUtility.ToJson(building)).ToArray();
        bool[] dirtyBefore = buildings.Select(building => EditorUtility.IsDirty(building)).ToArray();
        IWorldItemStackRuntime emptyItems = R28CallProxy.Create<IWorldItemStackRuntime>(
            (method, _) => method.Name switch
            {
                "get_ItemStackVersion" => 0,
                nameof(IWorldItemStackRuntime.GetAllStacks) => Array.Empty<WorldItemStackSnapshot>(),
                _ => throw new InvalidOperationException("Unexpected item mutation: " + method.Name)
            });
        ResourceUsageIndex index = new(
            catalog, emptyItems, new ResourceCombatEquipmentCatalog(content), content);
        RequireR28Link(index, "resource:log", "facility-fuel:1000");
        RequireR28Link(index, "material:low-fuel", "power-fuel:9810");
        RequireR28Link(index, "resource:mana-crystal", "power-fuel:9812");
        RequireR28Link(index, "resource:mana-crystal", "golem-recharge:1037");
        RequireR28Link(index, "resource:log", "facility:1607:supply:fuel");
        RequireR28(!index.GetConsumers("material:low-fuel")
            .Any(link => link.consumerId == "power-fuel:9811"),
            "The fuel-free water generator was indexed as a fuel consumer.");
        foreach (string itemId in new[] { "resource:log", "material:low-fuel", "resource:mana-crystal" })
        {
            IReadOnlyList<ProductionConsumerLink> links = index.GetConsumers(itemId);
            RequireR28(links.Select(link => link.consumerId).Distinct().Count() == links.Count,
                "Explicit consumption and generic supply produced duplicate consumer IDs.");
            RequireR28(JsonUtility.ToJson(new R28Links { values = links.ToArray() })
                == JsonUtility.ToJson(new R28Links { values = index.Get(" " + itemId + " ").ConsumerLinks.ToArray() }),
                "Consumer-only query changed dependency values or ordering.");
            string originalId = links[0].consumerId;
            links[0].consumerId = "r28:caller-edit";
            RequireR28(index.GetConsumers(itemId)[0].consumerId == originalId,
                "Consumer query exposed mutable index state.");
        }

        BuildingSO isolatedFuel = ScriptableObject.CreateInstance<BuildingSO>();
        try
        {
            BuildingAbilityCollection abilities = new();
            abilities.Add(new BuildingFuelConsumerAbility());
            isolatedFuel.ReplaceAbilities(abilities);
            RequireR28(!SurvivalFacilityWorkRules.IsEnvironmentalFuelConsumerDefinition(isolatedFuel),
                "A fuel field without an environmental consumption capability was accepted.");
            abilities.Add(new BuildingTemperatureAbility());
            RequireR28(SurvivalFacilityWorkRules.IsEnvironmentalFuelConsumerDefinition(isolatedFuel),
                "An environmental fuel consumer was rejected.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(isolatedFuel);
        }

        RequireR28(index.GetConsumers(null).Count == 0
            && index.GetConsumers("r28:unknown-item").Count == 0,
            "Unknown consumer query did not return an empty result.");
        VerifyR28SupportedRoutes(catalog, index);
        VerifyWaitingDemandProjection();
        for (int i = 0; i < buildings.Length; i++)
        {
            RequireR28(before[i] == EditorJsonUtility.ToJson(buildings[i])
                && dirtyBefore[i] == EditorUtility.IsDirty(buildings[i]),
                "Read-only usage queries changed a current building asset: " + buildings[i].name);
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONSUMER_READ_BATCH_CHECK") == "1")
            MeasureConsumerDefinitionReads(index);
        Debug.Log("R28_RESOURCE_USAGE_AND_ROUTE_SUPPORT=PASS");
    }

    private static int measuredConsumerCount;
    private static void MeasureConsumerDefinitionReads(ResourceUsageIndex index)
    {
        string[] ids = { "resource:log", "material:low-fuel", "resource:mana-crystal" };
        // Detached setup rows reproduce the former sort-and-copy body; no live
        // quantity or reservation state enters this immutable-definition benchmark.
        var inputs = ids.ToDictionary(id => id,
            id => index.GetConsumers(id).ToDictionary(link => link.consumerId, StringComparer.Ordinal),
            StringComparer.Ordinal);
        ProductionConsumerLink[] Before(string id) => inputs[id].Values.OrderBy(link => link.kind)
            .ThenBy(link => link.consumerId, StringComparer.Ordinal).Select(link => new ProductionConsumerLink {
                consumerId = link.consumerId, kind = link.kind,
                requiredResearchId = link.requiredResearchId, displayName = link.displayName
            }).ToArray();
        foreach (string id in ids)
            RequireR28(JsonUtility.ToJson(new R28Links { values = Before(id) })
                == JsonUtility.ToJson(new R28Links { values = index.GetConsumers(id).ToArray() }),
                "Sorted consumer definitions changed values or order.");
        double Sample(bool current)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int repeat = 0; repeat < 16; repeat++)
                foreach (string id in ids) measuredConsumerCount += current ? index.GetConsumers(id).Count : Before(id).Length;
            return (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }
        for (int i = 0; i < 3; i++) { Sample(false); Sample(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 6; pair++)
        {
            double beforeMs, currentMs;
            if ((pair & 1) == 0) { beforeMs = Sample(false); currentMs = Sample(true); }
            else { currentMs = Sample(true); beforeMs = Sample(false); }
            pairs.Add(new { beforeMs, currentMs });
        }
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "consumer-definition-read-regression.json"),
            Newtonsoft.Json.JsonConvert.SerializeObject(new {
                passed = true, items = ids, linkCounts = ids.Select(id => inputs[id].Count).ToArray(),
                readsPerSample = 16 * ids.Length, pairs, allocationMeasured = false,
                scope = "Actual catalog values/order/detached rows; former sort-and-copy body versus current public query. CPU only, no whole-FPS claim."
            }, Newtonsoft.Json.Formatting.Indented));
    }

    [Serializable]
    private sealed class R28Links { public ProductionConsumerLink[] values; }

    private static void VerifyR28SupportedRoutes(
        IResourceEconomyContentCatalog catalog,
        ResourceUsageIndex index)
    {
        ProductionConsumerLink supported = index.GetConsumers("resource:log")
            .First(link => link.kind == ProductionConsumerKind.RecipeInput);
        ProductionConsumerLink unsupported = index.GetConsumers("resource:log")
            .Single(link => link.consumerId == "facility-fuel:1000");
        IProductionDependencyCatalog dependencies = R28CallProxy.Create<IProductionDependencyCatalog>(
            (method, args) => method.Name == nameof(IProductionDependencyCatalog.GetConsumers)
                ? (string)args[0] == "resource:log"
                    ? new[] { supported, unsupported }
                    : Array.Empty<ProductionConsumerLink>()
                : throw new InvalidOperationException("Unexpected dependency query: " + method.Name));
        DungeonRuntimeAggregateRootStore roots = new();
        ProductionAggregateStateStore state = new(roots);
        ProductionBillRecord bill = ProductionBillRecord.Create(
            new ProductionBillId("r28:route-support"), "source:logging",
            new BuildingInstanceId("r28:source"), ProductionOrderMode.RepeatForever,
            0, 0, ProductionBatchStage.None, "r28:materials");
        bill.ReplaceDistributionPolicy(ProductionDistributionMode.FixedRatio,
            Array.Empty<ProductionConsumerRoutePolicy>());
        new ProductionAggregateStateSession(roots).AddBill(bill);
        R28DemandProvider provider = new();
        IProductionAssemblyBridge bridge = R28CallProxy.Create<IProductionAssemblyBridge>((method, args) =>
        {
            if (method.Name == "get_Facilities") return Array.Empty<ProductionFacilityHandle>();
            if (method.Name == nameof(IProductionAssemblyBridge.CaptureOutputCapability))
                throw new InvalidOperationException("R28 read-only projection has no materializer.");
            if (method.Name == nameof(IProductionAssemblyBridge.TryClassifyPhysicalOutputs))
            {
                // This read-only fixture has no output capability or materializer.
                args[1] = ProductionOutputCapabilityRoute.None;
                return false;
            }
            throw new NotSupportedException("Unexpected physical operation: " + method.Name);
        });
        float tickDelta = 1f;
        bool tickPaused = false;
        ProductionDistributionRuntime runtime = new(
            state, catalog, dependencies, new[] { provider }, bridge,
            R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
            R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(),
            R28CallProxy.Create<IGameClock>((method, _) => method.Name switch
            {
                "get_DeltaTime" => tickDelta,
                "get_IsPaused" => tickPaused,
                _ => throw new NotSupportedException(method.Name)
            }));
        RequireR28(runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput)
            && !runtime.SupportsConsumerKind(ProductionConsumerKind.FacilitySupply),
            "Distribution support did not follow the registered provider.");
        RequireR28(runtime.GetRouteStates(bill.billId).Single().policy.consumerId == supported.consumerId,
            "Default route queries included an unsupported consumer.");
        runtime.Tick();
        RequireR28(bill.routePolicies.Count == 1
            && bill.routePolicies[0].consumerId == supported.consumerId,
            "New route policies included an unsupported consumer.");
        RequireR28(Mathf.Approximately(bill.routePolicies[0].waitingSeconds, 1f),
            "Active consumer waiting time did not advance without buffered output.");
        ProductionConsumerRoutePolicy savedUnsupported = new()
        {
            consumerId = unsupported.consumerId, enabled = true,
            priority = 83, weight = 7, minimumReserve = 4, targetStock = 9
        };
        ProductionConsumerRoutePolicy savedMissing = new()
        {
            consumerId = "r28:removed-consumer", priority = 62, weight = 3
        };
        string savedUnsupportedJson = JsonUtility.ToJson(savedUnsupported);
        string savedMissingJson = JsonUtility.ToJson(savedMissing);
        bill.AddRoute(savedUnsupported);
        bill.AddRoute(savedMissing);
        runtime.Tick();
        RequireR28(bill.routePolicies.Count == 3
            && JsonUtility.ToJson(savedUnsupported) == savedUnsupportedJson
            && JsonUtility.ToJson(savedMissing) == savedMissingJson,
            "Policy synchronization changed or discarded a saved unsupported route.");
        RequireR28(Mathf.Approximately(bill.routePolicies[0].waitingSeconds, 2f),
            "Repeated waiting updates changed active consumer fairness.");
        IReadOnlyList<ProductionConsumerRouteState> states = runtime.GetRouteStates(bill.billId);
        RequireR28(states.Single(value => value.policy.consumerId == unsupported.consumerId)
                .blockedReason == "consumer-provider-unavailable"
            && states.Single(value => value.policy.consumerId == savedMissing.consumerId)
                .blockedReason == "consumer-definition-unavailable",
            "Saved unsupported routes did not retain explicit blocked states.");
        RequireR28(ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.FixedRatio, states)?.consumerId == supported.consumerId,
            "Unsupported routes changed the existing supported distribution choice.");

        R28RouteCommands commands = new();
        ProductionRoutePanelPresenter presenter = new(
            commands, catalog, dependencies, runtime, new R28UiText());
        ProductionBillSnapshot fresh = new() { RecipeId = bill.recipeId };
        RequireR28(presenter.BuildRoutePolicies(fresh).Single().consumerId == supported.consumerId,
            "Fresh UI policies included an unsupported consumer.");
        ProductionBillSnapshot snapshot = new()
        {
            BillId = bill.billId, RecipeId = bill.recipeId,
            DistributionMode = bill.distributionMode,
            RoutePolicies = bill.routePolicies.Select(policy => policy.Clone()).ToArray(),
            RouteStates = states
        };
        GameObject panel = new("R28RouteSupportFixture", typeof(RectTransform));
        try
        {
            List<GameObject> created = new();
            presenter.Render(panel.transform, snapshot, 0, null, created, _ => { });
            ProductionConsumerRoutePolicy[] policies = presenter.BuildRoutePolicies(snapshot).ToArray();
            for (int i = 0; i < policies.Length; i++)
            {
                Transform row = panel.transform.Find($"ProductionRoute_0_{i}");
                bool canEdit = policies[i].consumerId == supported.consumerId;
                RequireR28(row != null && row.GetComponentsInChildren<Button>().Length == (canEdit ? 3 : 0),
                    "The route UI exposed adjustment controls for an unsupported policy.");
                if (!canEdit)
                {
                    RequireR28(row.GetComponentsInChildren<TMP_Text>().Any(label =>
                            label.text.Contains("consumer-provider-unavailable")
                            || label.text.Contains("consumer-definition-unavailable")),
                        "The read-only route did not explain why it is blocked.");
                }
            }
            Button priority = panel.GetComponentsInChildren<Button>()
                .Single(button => button.name.StartsWith("ProductionRoutePriorityPlus_", StringComparison.Ordinal));
            priority.onClick.Invoke();
            RequireR28(commands.Routes.Single(policy => policy.consumerId == supported.consumerId).priority
                    == states.Single(value => value.policy.consumerId == supported.consumerId).policy.priority + 1
                && JsonUtility.ToJson(commands.Routes.Single(policy => policy.consumerId == unsupported.consumerId))
                    == savedUnsupportedJson,
                "Editing a supported route changed a saved unsupported policy.");
            provider.Enabled = false;
            RequireR28(!runtime.SupportsConsumerKind(ProductionConsumerKind.RecipeInput),
                "Distribution support was copied instead of queried from registered providers.");
            int calls = commands.Calls;
            priority.onClick.Invoke();
            RequireR28(commands.Calls == calls,
                "A stale control edited a route after its provider stopped supporting it.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(panel);
        }

        provider.Enabled = true;
        var activePolicy = bill.routePolicies.Single(value => value.consumerId == supported.consumerId);
        activePolicy.waitingSeconds = 7.5f;
        tickDelta = 0.25f;
        provider.CollectCalls = 0;
        int version = new ProductionAggregateStateSession(roots).BillVersion;
        runtime.Tick(); runtime.Tick(); runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 7.5f && provider.CollectCalls == 0
            && new ProductionAggregateStateSession(roots).BillVersion == version,
            "Subsecond age/version changed or demand was queried before its quantum.");
        runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 8.5f && provider.CollectCalls > 0,
            "Whole-second aging lost accumulated time or the legacy fraction.");
        tickDelta = 3.25f; runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 11.5f, "A long frame lost whole waiting seconds.");
        tickPaused = true; tickDelta = 1f; runtime.Tick(); tickPaused = false;
        RequireR28(activePolicy.waitingSeconds == 11.5f, "Paused waiting advanced.");
        RequireR28(catalog.TryGetRecipe(bill.recipeId, out var waitingRecipe), "Waiting recipe missing.");
        var updateWaiting = (UpdateWaiting)typeof(ProductionDistributionRuntime)
            .GetMethod("UpdateWaitingTimes", BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate(typeof(UpdateWaiting), runtime);
        provider.CollectCalls = 0;
        RequireR28(updateWaiting(bill, waitingRecipe,
                new HashSet<string>(StringComparer.Ordinal) { supported.consumerId }, 0f)
            && activePolicy.waitingSeconds == 0f && provider.CollectCalls == 0,
            "Selection did not clear waiting immediately between samples.");
        activePolicy.enabled = false; tickDelta = 0.75f; runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 0f, "Disabled demand aged.");
        activePolicy.enabled = true;
        provider.TargetsByItem = new() { ["resource:log"] = new[] {
            new ProductionConsumerDemandTarget { DemandQuantity = 2, ReservationLimit = 2,
                DestinationId = "r28:blocked", BlockedReason = "r365-blocked" } } };
        tickDelta = 1f; runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 0f, "Blocked demand aged.");
        provider.TargetsByItem = null;
        activePolicy.waitingSeconds = 86399.75f; runtime.Tick();
        RequireR28(activePolicy.waitingSeconds == 86400f, "Waiting saturation changed.");
        tickDelta = 0.75f; runtime.Tick();
        var restoredPolicy = JsonUtility.FromJson<ProductionConsumerRoutePolicy>(
            JsonUtility.ToJson(new ProductionConsumerRoutePolicy {
                consumerId = supported.consumerId, enabled = true, waitingSeconds = 7.5f }));
        var session = new ProductionAggregateStateSession(roots);
        session.Restore(ProductionBillRestoreCandidate.Create(new DungeonProductionBillSaveData(), 1, 1));
        var restoredBill = ProductionBillRecord.Create(bill.billId, bill.recipeId,
            bill.buildingInstanceId, ProductionOrderMode.RepeatForever, 0, 0,
            ProductionBatchStage.None, "r28:materials");
        restoredBill.AddRoute(restoredPolicy); session.AddBill(restoredBill);
        tickDelta = 0.25f; runtime.Tick();
        RequireR28(restoredPolicy.waitingSeconds == 7.5f && activePolicy.waitingSeconds == 86400f,
            "Restore inherited the old fraction or changed the previous root.");
        runtime.Tick(); runtime.Tick(); runtime.Tick();
        RequireR28(restoredPolicy.waitingSeconds == 8.5f,
            "Restored waiting did not resume whole-second accumulation.");
        Debug.Log("PRODUCTION_WAIT_QUANTIZATION=PASS; game_seconds=1; fraction; long_frame; selection; disabled_blocked; cap; paused; restore_root");
    }

    private static void RequireR28Link(ResourceUsageIndex index, string itemId, string consumerId) =>
        RequireR28(index.GetConsumers(itemId).Count(link => link.consumerId == consumerId
            && link.kind == ProductionConsumerKind.FacilitySupply) == 1,
            "Missing or duplicate explicit consumer: " + consumerId);

    private static void RequireR28(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class R28DemandProvider : IProductionConsumerDemandProvider
    {
        public bool Enabled = true;
        public int CollectCalls;
        public Dictionary<string, ProductionConsumerDemandTarget[]> TargetsByItem;
        public Dictionary<string, ProductionConsumerDemandTarget[]> TargetsByConsumer;
        public bool Supports(ProductionConsumerKind kind) =>
            Enabled && kind == ProductionConsumerKind.RecipeInput;
        public void Collect(ProductionConsumerDemandContext context,
            ICollection<ProductionConsumerDemandTarget> destination)
        {
            CollectCalls++;
            if (TargetsByConsumer != null)
            {
                foreach (var target in TargetsByConsumer[context.Link.consumerId]) destination.Add(target);
                return;
            }
            if (TargetsByItem != null)
            {
                foreach (var target in TargetsByItem[context.ItemId]) destination.Add(target);
                return;
            }
            destination.Add(new()
            {
                RuntimeConsumerId = context.Link.consumerId,
                DestinationId = "r28:recipe-input", DemandQuantity = 2, ReservationLimit = 2
            });
        }
    }

    private delegate bool UpdateWaiting(ProductionBillRecord bill, ProductionRecipeSO recipe,
        ISet<string> selected, float delta,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> links = null);

    private static void VerifyWaitingDemandProjection()
    {
        var recipe = ScriptableObject.CreateInstance<ProductionRecipeSO>();
        try
        {
            recipe.Configure("r232:waiting", "Waiting fixture", "", "r232:facility", BuiltInWorkTypeIds.Craft.Value,
                "", 1f, Array.Empty<ItemAmountDefinition>(), new[] {
                    new ProductionOutputDefinition("output:main", ProductionOutputRole.Main, "r232:a", 1),
                    new ProductionOutputDefinition("output:byproduct", ProductionOutputRole.Byproduct, "r232:b", 1) });
            var roots = new DungeonRuntimeAggregateRootStore();
            var state = new ProductionAggregateStateStore(roots);
            var bill = ProductionBillRecord.Create(new ProductionBillId("r232:bill"), recipe.RecipeId,
                new BuildingInstanceId("r232:source"), ProductionOrderMode.RepeatForever,
                0, 0, ProductionBatchStage.None, "r232:materials");
            var policy = new ProductionConsumerRoutePolicy { consumerId = "r232:consumer", enabled = true };
            bill.AddRoute(policy);
            new ProductionAggregateStateSession(roots).AddBill(bill);
            var link = new ProductionConsumerLink { consumerId = policy.consumerId, kind = ProductionConsumerKind.RecipeInput };
            var provider = new R28DemandProvider { TargetsByItem = new() };
            var runtime = new ProductionDistributionRuntime(state,
                R28CallProxy.Create<IResourceEconomyContentCatalog>((method, args) => {
                    if (method.Name != nameof(IResourceEconomyContentCatalog.TryGetRecipe)) throw new NotSupportedException(method.Name);
                    args[1] = recipe; return true;
                }),
                R28CallProxy.Create<IProductionDependencyCatalog>((method, _) => method.Name == nameof(IProductionDependencyCatalog.GetConsumers)
                    ? new[] { link } : throw new NotSupportedException(method.Name)),
                new[] { provider }, R28CallProxy.Create<IProductionAssemblyBridge>(),
                R28CallProxy.Create<IProductionPreparedOutputRoutingAuthority>(),
                R28CallProxy.Create<IProductionPreparedOutputExactRouteLifecycle>(), R28CallProxy.Create<IGameClock>());
            var update = (UpdateWaiting)typeof(ProductionDistributionRuntime)
                .GetMethod("UpdateWaitingTimes", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(UpdateWaiting), runtime);
            ProductionConsumerDemandTarget Target(int demand, int reserved, string blocked = "") => new() {
                DemandQuantity = demand, ReservedQuantity = reserved, ReservationLimit = Math.Max(demand, reserved),
                BlockedReason = blocked, DestinationId = "r232:destination" };
            var selected = new HashSet<string>(StringComparer.Ordinal);
            void Compare(float initial, float expected)
            {
                policy.waitingSeconds = initial;
                var full = runtime.GetRouteStates(bill.billId).Single();
                float old = selected.Contains(policy.consumerId) ? 0f
                    : policy.enabled && string.IsNullOrWhiteSpace(full.blockedReason) && full.currentDemand > full.reservedQuantity
                        ? Mathf.Min(86400f, initial + 1f) : initial;
                RequireR28(old == expected, "Waiting fixture's full projection disagrees with its known demand.");
                bool changed = update(bill, recipe, selected, 1f);
                RequireR28(policy.waitingSeconds == expected && changed == !Mathf.Approximately(initial, expected),
                    "Waiting scalar projection changed fairness or the changed flag.");
            }
            provider.TargetsByItem["r232:a"] = new[] { Target(2, 0), Target(100, 80, "material-missing") };
            provider.TargetsByItem["r232:b"] = new[] { Target(3, 1) };
            var active = runtime.GetRouteStates(bill.billId).Single();
            RequireR28(active.currentDemand == 5 && active.reservedQuantity == 1 && active.activeConsumerCount == 2,
                "Blocked targets polluted usable demand totals.");
            Compare(5f, 6f);
            provider.TargetsByItem["r232:a"] = new[] { Target(0, 5) };
            provider.TargetsByItem["r232:b"] = new[] { Target(2, 0) };
            Compare(5f, 5f); // One active output does not override the combined reserved quantity.
            provider.TargetsByItem["r232:a"] = new[] { Target(2, 0, "material-missing") };
            provider.TargetsByItem["r232:b"] = Array.Empty<ProductionConsumerDemandTarget>();
            Compare(5f, 5f);
            provider.TargetsByItem["r232:a"] = new[] { Target(0, 0) };
            policy.minimumReserve = 4; Compare(5f, 6f);
            policy.minimumReserve = 0; policy.targetStock = 7; Compare(5f, 6f);
            policy.enabled = false; Compare(5f, 5f);
            selected.Add(policy.consumerId); Compare(5f, 0f);
            selected.Clear(); policy.enabled = true; Compare(86399.5f, 86400f);
            policy.targetStock = 0;
            provider.TargetsByItem["r232:a"] = new[] { Target(1, 1) };
            Compare(5f, 5f); // A later query reads the new demand rather than retaining the earlier result.
            Debug.Log("PRODUCTION_WAITING_PROJECTION=PASS; mixed outputs; blocked targets; reserves; selected/disabled; cap; fresh demand");
        }
        finally { UnityEngine.Object.DestroyImmediate(recipe); }
    }

    private sealed class R28RouteCommands : IProductionDistributionPolicyCommand
    {
        public int Calls;
        public IReadOnlyList<ProductionConsumerRoutePolicy> Routes;
        public ProductionBillCommandResult SetDistributionPolicy(ProductionBillId billId,
            ProductionDistributionMode mode, IReadOnlyList<ProductionConsumerRoutePolicy> routes)
        {
            Calls++;
            Routes = routes.Select(route => route.Clone()).ToArray();
            return ProductionBillCommandResult.Success(billId);
        }
    }

    private sealed class R28UiText : IProductionUiTextQuery
    {
        public string Get(ProductionUiTextId textId, params object[] arguments) =>
            textId + ":" + string.Join(",", arguments);
    }

    public class R28CallProxy : DispatchProxy
    {
        private Func<MethodInfo, object[], object> invoke;
        public static T Create<T>(Func<MethodInfo, object[], object> invoke = null) where T : class
        {
            T proxy = DispatchProxy.Create<T, R28CallProxy>();
            ((R28CallProxy)(object)proxy).invoke = invoke;
            return proxy;
        }
        protected override object Invoke(MethodInfo targetMethod, object[] args) =>
            invoke != null ? invoke(targetMethod, args)
                : throw new NotSupportedException("Unexpected operation: " + targetMethod.Name);
    }

    public static ProductionNetworkCoverageSnapshot LastCoverage { get; private set; }

    private static readonly HashSet<string> StrategicIntermediates = new(
        new[]
        {
            "material:black-powder",
            "component:machine-parts",
            "component:precision-parts",
            "component:rune-conductor",
            "component:growth-frame"
        },
        StringComparer.Ordinal);

    [MenuItem("Tools/DungeonStory/Economy/Validate Branched Production V3")]
    public static void RunFromMenu()
    {
        IReadOnlyList<string> failures = Validate();
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(string.Join("\n", failures));
        }
        Debug.Log("Branched production V3 validation passed.");
    }

    public static IReadOnlyList<string> Validate()
    {
        ResourceItemDefinitionSO[] items = AssetDatabase.FindAssets("t:ResourceItemDefinitionSO")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ResourceItemDefinitionSO>)
            .Where(item => item != null)
            .ToArray();
        ProductionRecipeSO[] recipes = Resources.LoadAll<ProductionRecipeSO>(
            ProductionRecipeSO.ResourcePath);
        CombatEquipmentDefinitionSO[] equipment =
            Resources.LoadAll<CombatEquipmentDefinitionSO>(
                ResourceCombatEquipmentCatalog.ResourcePath);
        CraftMaterialDefinitionSO[] craftMaterials =
            Resources.LoadAll<CraftMaterialDefinitionSO>(
                CraftMaterialDefinitionSO.ResourcePath);
        CropDefinitionSO[] crops = Resources.LoadAll<CropDefinitionSO>(
            CropDefinitionSO.ResourcePath);
        SurgicalProcedureSO[] procedures = Resources.LoadAll<SurgicalProcedureSO>(
            SurgicalProcedureSO.ResourcePath);
        Dictionary<string, ResourceItemDefinitionSO> byId = items
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.ItemId))
            .GroupBy(item => item.ItemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> consumers = byId.Keys.ToDictionary(
            id => id,
            _ => new HashSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        Dictionary<string, List<ProductionRecipeSO>> producers = byId.Keys.ToDictionary(
            id => id,
            _ => new List<ProductionRecipeSO>(),
            StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> acquisitionProducers = byId.Keys.ToDictionary(
            id => id,
            _ => new HashSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        List<string> failures = new();

        string[] duplicateIds = items
            .Where(item => item != null)
            .GroupBy(item => item.ItemId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        foreach (string duplicate in duplicateIds)
        {
            failures.Add($"duplicate item id: {duplicate}");
        }

        foreach (IGrouping<string, ProductionRecipeSO> duplicate in recipes
                     .Where(recipe => recipe != null)
                     .GroupBy(recipe => recipe.RecipeId, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            failures.Add($"duplicate recipe id: {duplicate.Key}");
        }

        foreach (IGrouping<int, ProductionRecipeSO> duplicate in recipes
                     .Where(recipe => recipe != null)
                     .GroupBy(recipe => recipe.id)
                     .Where(group => group.Count() > 1))
        {
            failures.Add(
                $"duplicate recipe numeric id: {duplicate.Key} "
                + $"({string.Join(", ", duplicate.Select(recipe => recipe.name))})");
        }

        BuildingSO[] buildings = AssetDatabase.FindAssets(
                "t:BuildingSO",
                new[] { "Assets/Resources/SO/Building" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<BuildingSO>)
            .Where(building => building != null)
            .ToArray();
        HashSet<string> workstationTags = buildings
            .Select(building => building.GetProductionWorkstationAbility()?.WorkstationTag)
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .ToHashSet(StringComparer.Ordinal);

        foreach (ProductionRecipeSO recipe in recipes.Where(recipe => recipe != null))
        {
            bool requiresPhysicalWorkstation = recipe.RecipeId.StartsWith(
                "recipe:",
                StringComparison.Ordinal)
                && !recipe.RecipeId.StartsWith("recipe:surgery:", StringComparison.Ordinal);
            if (requiresPhysicalWorkstation
                && !workstationTags.Contains(recipe.WorkstationTag)
                && !buildings.Any(building => building.HasSemanticTag(recipe.FacilityTag)))
            {
                failures.Add($"{recipe.RecipeId}: missing workstation tag {recipe.WorkstationTag}");
            }
            foreach (ItemAmountDefinition input in recipe.Inputs)
            {
                if (input == null)
                {
                    continue;
                }
                if (input.ItemId.StartsWith("stock-item:", StringComparison.Ordinal))
                {
                    failures.Add($"{recipe.RecipeId}: abstract input {input.ItemId}");
                }
                if (!byId.ContainsKey(input.ItemId))
                {
                    failures.Add($"{recipe.RecipeId}: unknown input {input.ItemId}");
                    continue;
                }
                consumers[input.ItemId].Add(recipe.RecipeId);
            }
            foreach (ProductionOutputDefinition output in recipe.Outputs)
            {
                if (output == null)
                {
                    failures.Add($"{recipe.RecipeId}: unknown output {output?.ItemId}");
                    continue;
                }
                if (!producers.TryGetValue(output.ItemId, out List<ProductionRecipeSO> list))
                {
                    if (!recipe.RecipeId.StartsWith(
                            "recipe:surgery:",
                            StringComparison.Ordinal))
                    {
                        failures.Add($"{recipe.RecipeId}: unknown output {output.ItemId}");
                    }
                    continue;
                }
                list.Add(recipe);
            }
        }

        foreach (CombatEquipmentDefinitionSO definition in equipment.Where(value => value != null))
        {
            foreach (CraftMaterialDefinitionSO material in craftMaterials
                         .Where(definition.AllowsMaterial))
            {
                if (consumers.TryGetValue(material.ItemId, out HashSet<string> links))
                {
                    links.Add($"equipment:{definition.EquipmentId}");
                }
            }
            foreach (ItemAmountDefinition component in definition.RequiredComponentInputs)
            {
                if (component != null && consumers.TryGetValue(component.ItemId, out HashSet<string> links))
                {
                    links.Add($"equipment:{definition.EquipmentId}");
                }
            }
            if (definition is CombatWeaponSO weapon)
            {
                foreach (ItemDefinitionId ammunitionItemId in
                         weapon.CompatibleAmmunitionItemIds)
                {
                    if (consumers.TryGetValue(
                            ammunitionItemId.Value,
                            out HashSet<string> ammunitionLinks))
                    {
                        ammunitionLinks.Add(
                            $"equipment-ammunition:{weapon.EquipmentId}");
                    }
                }
            }
        }
        foreach (SurgicalProcedureSO procedure in procedures.Where(value => value != null))
        {
            foreach (SurgicalMaterialRequirement material in procedure.Materials)
            {
                if (material != null && consumers.TryGetValue(material.itemId, out HashSet<string> links))
                {
                    links.Add($"medical:{procedure.ProcedureId}");
                }
            }
        }
        foreach (EnvironmentalWorkwearSO workwear in
                 Resources.LoadAll<EnvironmentalWorkwearSO>(
                     EnvironmentalWorkwearSO.ResourcePath))
        {
            if (workwear != null
                && consumers.TryGetValue(
                    workwear.ItemDefinitionId,
                    out HashSet<string> links))
            {
                links.Add($"environment-workwear:{workwear.WorkwearId}");
            }
        }
        ApparelDefinitionSO[] apparelDefinitions = AssetDatabase.FindAssets(
                "t:ApparelDefinitionSO",
                new[] { "Assets/Resources/SO/Apparel" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<ApparelDefinitionSO>)
            .Where(value => value != null)
            .ToArray();
        TextileMaterialDefinitionSO[] textileMaterials = AssetDatabase.FindAssets(
                "t:TextileMaterialDefinitionSO",
                new[] { "Assets/Resources/SO/Apparel" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<TextileMaterialDefinitionSO>)
            .Where(value => value != null)
            .ToArray();
        foreach (ApparelDefinitionSO apparelDefinition in apparelDefinitions)
        {
            if (consumers.TryGetValue(
                    apparelDefinition.PhysicalItemId,
                    out HashSet<string> apparelLinks))
            {
                apparelLinks.Add($"apparel-equip:{apparelDefinition.ApparelId}");
            }
            foreach (TextileMaterialDefinitionSO textileMaterial in textileMaterials)
            {
                if ((textileMaterial.Tags & apparelDefinition.AllowedMaterialTags) != 0
                    && consumers.TryGetValue(
                        textileMaterial.PhysicalItemId,
                        out HashSet<string> materialLinks))
                {
                    materialLinks.Add(
                        $"apparel-material:{apparelDefinition.ApparelId}");
                }
            }
        }
        AddConsumer(consumers, "tool:sewing-kit", "apparel-repair:tool");
        AddConsumer(consumers, "material:sewing-thread", "apparel-repair:thread");
        AddConsumer(consumers, "material:sewing-thread", "apparel-alteration:thread");
        AddConsumer(consumers, "material:mending-scrap", "apparel-repair:patch");
        AddConsumer(consumers, "material:mending-scrap", "apparel-alteration:patch");
        foreach (PhysicalItemRuntimeConsumerCatalog.Link link in
                 PhysicalItemRuntimeConsumerCatalog.All)
        {
            AddConsumer(consumers, link.ItemId, link.OwnerId);
        }
        foreach (GuestRequestDefinitionSO guest in
                 Resources.LoadAll<GuestRequestDefinitionSO>(string.Empty))
        {
            AddConsumableRequirementLinks(
                guest?.StableId,
                guest?.serviceRequirements,
                consumers);
        }
        foreach (FactionContractDefinitionSO contract in
                 Resources.LoadAll<FactionContractDefinitionSO>(string.Empty))
        {
            AddConsumableRequirementLinks(
                contract?.StableId,
                contract?.completionRequirements,
                consumers);
        }
        foreach (CropDefinitionSO crop in crops.Where(value => value != null))
        {
            if (producers.TryGetValue(crop.HarvestItemId, out List<ProductionRecipeSO> list)
                && list.Count == 0)
            {
                list.Add(null);
            }
            if (consumers.TryGetValue(crop.SeedItemId, out HashSet<string> seedLinks))
            {
                seedLinks.Add($"crop-sowing:{crop.CropId}");
            }
        }

        foreach (BuildingSO building in buildings)
        {
            BuildingWorkAmountAbility workAmount =
                building.GetAbility<BuildingWorkAmountAbility>();
            if (workAmount == null || workAmount.ConstructionMaterials.Count == 0)
            {
                failures.Add(
                    $"building:{building.id}: missing concrete construction materials");
                continue;
            }

            HashSet<string> materialIds = new(StringComparer.Ordinal);
            foreach (ItemAmountDefinition material in workAmount.ConstructionMaterials)
            {
                string itemId = material?.ItemId?.Trim() ?? string.Empty;
                if (material == null
                    || material.Amount <= 0
                    || itemId.Length == 0
                    || itemId.StartsWith("stock-item:", StringComparison.Ordinal)
                    || !consumers.TryGetValue(itemId, out HashSet<string> links))
                {
                    failures.Add(
                        $"building:{building.id}: invalid construction material {itemId}");
                    continue;
                }

                if (!materialIds.Add(itemId))
                {
                    failures.Add(
                        $"building:{building.id}: duplicate construction material {itemId}");
                    continue;
                }

                links.Add($"construction:{building.id}");
            }

            BuildingProductionWorkstationAbility workstation =
                building.GetProductionWorkstationAbility();
            if (workstation != null
                && consumers.TryGetValue(
                    workstation.StockSensorInstallationItemId,
                    out HashSet<string> stockSensorLinks))
            {
                stockSensorLinks.Add($"production-stock-sensor:{building.id}");
            }
            if (workstation != null
                && EquipmentProgressionWorkstationTags.IsModuleProcess(
                    workstation.WorkstationTag)
                && consumers.TryGetValue(
                    PhysicalItemIds.EquipmentModule,
                    out HashSet<string> moduleProcessLinks))
            {
                moduleProcessLinks.Add(
                    $"equipment-module-process:{building.id}:{workstation.WorkstationTag}");
            }

            BuildingCropPlotAbility cropPlot =
                building.GetAbility<BuildingCropPlotAbility>();
            foreach (ItemAmountDefinition cycleSupply in
                     cropPlot?.CycleSupplyInputs
                     ?? Array.Empty<ItemAmountDefinition>())
            {
                if (cycleSupply != null
                    && consumers.TryGetValue(
                        cycleSupply.ItemId,
                        out HashSet<string> cropSupplyLinks))
                {
                    cropSupplyLinks.Add($"crop-cycle-supply:{building.id}");
                }
            }

            BuildingEquipmentMaintenanceAbility maintenance =
                building.GetAbility<BuildingEquipmentMaintenanceAbility>();
            if (maintenance != null
                && consumers.TryGetValue(
                    maintenance.RepairSupplyItemId,
                    out HashSet<string> maintenanceLinks))
            {
                maintenanceLinks.Add($"equipment-maintenance:{building.id}");
            }

            DefenseFacilityData defense = building.Defense;
            if (defense?.UsesPhysicalSupply == true
                && consumers.TryGetValue(
                    defense.supplyItemId?.Trim() ?? string.Empty,
                    out HashSet<string> defenseSupplyLinks))
            {
                defenseSupplyLinks.Add($"defense-supply:{building.id}");
            }
        }

        string expeditionToolItemId = OffenseSupplyCatalog.GetPhysicalItemId(
            OffenseSupplyType.Tools);
        if (consumers.TryGetValue(
                expeditionToolItemId,
                out HashSet<string> expeditionToolLinks))
        {
            expeditionToolLinks.Add("offense-supply:tools");
        }

        if (acquisitionProducers.TryGetValue(
                PhysicalItemIds.EquipmentModule,
                out HashSet<string> moduleRewardSources))
        {
            foreach (EquipmentExpeditionRewardKind kind in
                     Enum.GetValues(typeof(EquipmentExpeditionRewardKind)))
            {
                moduleRewardSources.Add(
                    EquipmentExpeditionRewardSourceIds.ForModule(kind));
            }
        }

        foreach (ResourceItemDefinitionSO item in items.Where(value => value != null))
        {
            HashSet<string> links = consumers[item.ItemId];
            if (item.TryGetFeature(out FoodItemFeature _))
            {
                links.Add($"item-consumption:{item.ItemId}");
            }
            if (item.TryGetFeature(out MedicineItemFeature medicine)
                && (medicine.supportsInjuryTreatment
                    || medicine.treatmentPotency > 0f
                    || medicine.infectionReduction > 0f
                    || medicine.detoxReduction > 0f
                    || medicine.painReduction > 0f))
            {
                links.Add($"item-treatment:{item.ItemId}");
            }
            if (item.TryGetFeature(out MedicalProcedureSupplyItemFeature procedureSupply)
                && !string.IsNullOrWhiteSpace(procedureSupply.procedureId))
            {
                links.Add($"medical-procedure:{procedureSupply.procedureId.Trim()}");
            }
            if (item.TryGetFeature(out CropTreatmentItemFeature cropTreatment))
            {
                links.Add($"crop-treatment:{cropTreatment.treatmentKind}");
            }
            if (item.TryGetFeature(out PathogenSampleItemFeature sample)
                && !string.IsNullOrWhiteSpace(sample.diseaseId))
            {
                acquisitionProducers[item.ItemId].Add(
                    $"diagnostic-sampling:{sample.diseaseId.Trim()}");
            }
            if (string.Equals(
                item.ItemId,
                "medicine:mycelial-culture-pack",
                StringComparison.Ordinal))
            {
                acquisitionProducers[item.ItemId].Add(
                    "medical-procedure:mycelial-culture-harvest");
            }
            if (item.TryGetFeature(out SubstanceItemFeature substance)
                && !string.IsNullOrWhiteSpace(substance.substanceId))
            {
                links.Add($"substance:{substance.substanceId.Trim()}");
            }
            if (item.TryGetFeature(out InstallationItemFeature installation)
                && installation.buildingDefinitionId >= 0)
            {
                links.Add(
                    $"building-installation:{installation.buildingDefinitionId}");
            }
            if (item.TryGetFeature(out BlueprintItemFeature blueprint)
                && !string.IsNullOrWhiteSpace(blueprint.targetResearchId))
            {
                links.Add(
                    $"research-blueprint:{blueprint.targetResearchId.Trim()}");
            }
            if (item.Kind != ResourceItemKind.Intermediate
                && item.TryGetFeature(out MarketItemFeature market)
                && market.saleRate > 0f
                && item.UnitPrice > 0)
            {
                links.Add($"market-sale:{item.ItemId}");
            }
            if (string.Equals(
                item.ItemId,
                EquipmentProgressionItemIds.LineageSeal,
                StringComparison.Ordinal))
            {
                links.Add("equipment-lineage:history-transfer");
            }

            foreach (BuildingSO building in buildings)
            {
                BuildingFacilitySupplyAbility supply =
                    building.GetAbility<BuildingFacilitySupplyAbility>();
                if (supply?.profiles == null)
                {
                    continue;
                }
                foreach (FacilitySupplyProfile profile in supply.profiles)
                {
                    if (profile != null && profile.Allows(item))
                    {
                        links.Add(
                            $"facility:{building.id}:supply:{profile.kind.ToString().ToLowerInvariant()}");
                    }
                }
            }
        }

        HashSet<string> reusablePackageContainers = items
            .Where(value => value != null
                && value.TryGetFeature(out PackagedLotItemFeature package)
                && package.tareDisposition
                    == PackageTareDisposition.ReusableContainerReturn
                && !string.IsNullOrWhiteSpace(package.containerItemId))
            .Select(value =>
            {
                value.TryGetFeature(out PackagedLotItemFeature package);
                return package.containerItemId.Trim();
            })
            .ToHashSet(StringComparer.Ordinal);
        Dictionary<string, int> memo = new(StringComparer.Ordinal);
        foreach (ResourceItemDefinitionSO item in items.Where(value => value != null))
        {
            int minimum = reusablePackageContainers.Contains(item.ItemId)
                ? 1
                : StrategicIntermediates.Contains(item.ItemId)
                ? 3
                : item.Kind == ResourceItemKind.Intermediate ? 2 : 1;
            int count = consumers[item.ItemId].Count(id =>
                !id.StartsWith("sink:", StringComparison.Ordinal));
            if (count < minimum)
            {
                failures.Add($"{item.ItemId}: real consumers {count}, required {minimum}");
            }
            if (producers[item.ItemId].Count == 0
                && acquisitionProducers[item.ItemId].Count == 0
                && item.Kind != ResourceItemKind.Raw
                && item.ItemId is not "offense:unappraised-loot"
                && item.ItemId is not "resource:rune-dust"
                && item.ItemId is not EquipmentProgressionItemIds.LineageSeal)
            {
                failures.Add($"{item.ItemId}: no producer");
            }
            int depth = MeasureDepth(
                item.ItemId,
                byId,
                producers,
                memo,
                new HashSet<string>(StringComparer.Ordinal));
            if (depth > 4)
            {
                failures.Add($"{item.ItemId}: depth {depth} exceeds 4");
            }
        }

        ValidateSupplyValue(byId, "resource:log", 10f, 0f, failures);
        ValidateSupplyValue(byId, "material:low-fuel", 6f, 0f, failures);
        ValidateSupplyValue(byId, "resource:coal", 20f, 0f, failures);
        ValidateSupplyValue(byId, "material:charcoal", 24f, 0f, failures);
        ValidateSupplyValue(byId, "feed:hay", 0f, 8f, failures);
        ValidateSupplyValue(byId, "feed:silage", 4f, 14f, failures);
        ValidateSupplyValue(byId, "feed:dog-food", 0f, 14f, failures);
        if (byId.TryGetValue("material:black-powder", out ResourceItemDefinitionSO powder)
            && powder.FuelValue > 0f)
        {
            failures.Add("black powder must not be accepted as facility fuel");
        }

        ProductionConsumerRouteState blockedHigh = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "high",
                priority = 100,
                weight = 10
            },
            currentDemand = 10,
            blockedReason = "other material missing"
        };
        ProductionConsumerRouteState availableLow = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "low",
                priority = 10,
                weight = 1,
                waitingSeconds = 3000f
            },
            currentDemand = 2
        };
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.DemandWeighted,
                new[] { blockedHigh, availableLow })?.consumerId != "low")
        {
            failures.Add("blocked high-priority route prevents another branch");
        }
        blockedHigh.blockedReason = string.Empty;
        blockedHigh.policy.priority = 80;
        blockedHigh.policy.waitingSeconds = 0f;
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.StrictPriority,
                new[] { blockedHigh, availableLow })?.consumerId != "low")
        {
            failures.Add("waiting-time aging does not prevent branch starvation");
        }

        ProductionConsumerRouteState fixedRatioHeavy = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "fixed-heavy",
                weight = 1
            },
            currentDemand = 12,
            reservedQuantity = 3,
            reservationLimit = 12
        };
        ProductionConsumerRouteState fixedRatioLight = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "fixed-light",
                weight = 3
            },
            currentDemand = 12,
            reservedQuantity = 3,
            reservationLimit = 12
        };
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.FixedRatio,
                new[] { fixedRatioHeavy, fixedRatioLight })?.consumerId
            != "fixed-light")
        {
            failures.Add("fixed-ratio routing ignored the authored branch weight");
        }

        ProductionConsumerRouteState targetStockRoute = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "target-stock",
                priority = 100
            },
            currentDemand = 10,
            reservationLimit = 10,
            stage = ProductionDistributionStage.TargetStock
        };
        availableLow.policy.waitingSeconds = 0f;
        availableLow.stage = ProductionDistributionStage.ActiveDemand;
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.StrictPriority,
                new[] { targetStockRoute, availableLow })?.consumerId != "low")
        {
            failures.Add("target-stock routing ran before active downstream demand");
        }

        ProductionConsumerRouteState cappedReserve = new()
        {
            policy = new ProductionConsumerRoutePolicy
            {
                consumerId = "minimum-reserve",
                minimumReserve = 5
            },
            currentDemand = 5,
            reservedQuantity = 2,
            reservationLimit = 5,
            stage = ProductionDistributionStage.MinimumReserve
        };
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.DemandWeighted,
                new[] { cappedReserve })?.consumerId != "minimum-reserve")
        {
            failures.Add("minimum-reserve routing was blocked by an obsolete batch cap");
        }

        blockedHigh.blockedReason = "other-material-missing";
        availableLow.blockedReason = "consumer-output-full";
        if (ProductionDistributionPlanner.SelectNext(
                ProductionDistributionMode.DemandWeighted,
                new[] { blockedHigh, availableLow }) != null)
        {
            failures.Add("all blocked routes did not yield to warehouse/overflow fallback");
        }
        blockedHigh.blockedReason = string.Empty;
        availableLow.blockedReason = string.Empty;

        DungeonProductionBillSaveData save = new()
        {
            installedStockSensorFacilityIds = new List<string> { "facility:test" },
            installedStockSensors = new List<
                ProductionInstalledStockSensorSaveData>
            {
                new()
                {
                    facilityId = "facility:test",
                    itemId = "component:stock-sensor-panel",
                    inputOperationId =
                        ProductionStockSensorRuntime.BuildPhysicalOperationId(
                            "facility:test",
                            1),
                    inputCommitId = "physical-batch-disposition:3:production-stock-sensor-install:facility:test:1:1:1000",
                    inputSourceStackId = "stack:stock-sensor:fixture",
                    embeddedMassGrams = 1000L
                }
            },
            bills = new List<ProductionBillSaveData>
            {
                new()
                {
                    billId = "production-bill:test",
                    recipeId = "recipe:test",
                    buildingInstanceId = "building:test",
                    mode = ProductionOrderMode.RepeatForever,
                    outputDestinationId = "production-output:building:test",
                    outputReservations = new List<ProductionOutputReservationSaveData>
                    {
                        new() { itemId = "material:paper", amount = 4 }
                    },
                    distributionMode = ProductionDistributionMode.FixedRatio,
                    routePolicies = new List<ProductionConsumerRoutePolicy>
                    {
                        new() { consumerId = "recipe:branch", weight = 3 }
                    },
                    selectedSupplies = new List<ProductionSelectedSupplySaveData>
                    {
                        new() { supplyKey = "fuel:test", itemId = "material:charcoal" }
                    }
                }
            }
        };
        DungeonProductionBillSaveData roundTrip =
            JsonUtility.FromJson<DungeonProductionBillSaveData>(
                JsonUtility.ToJson(save));
        if (roundTrip?.version != DungeonProductionBillSaveData.CurrentVersion
            || roundTrip?.bills?.SingleOrDefault()?.mode
                != ProductionOrderMode.RepeatForever
            || roundTrip.bills[0].outputReservations.Single().amount != 4
            || roundTrip.bills[0].routePolicies.Single().weight != 3
            || roundTrip.bills[0].selectedSupplies.Single().itemId
                != "material:charcoal"
            || roundTrip.installedStockSensorFacilityIds.Single()
                != "facility:test")
        {
            failures.Add("production current-version save round trip lost network state");
        }

        int consumerOrphans = items.Count(item =>
        {
            int minimum = reusablePackageContainers.Contains(item.ItemId)
                ? 1
                : StrategicIntermediates.Contains(item.ItemId)
                ? 3
                : item.Kind == ResourceItemKind.Intermediate ? 2 : 1;
            return consumers[item.ItemId].Count(id =>
                !id.StartsWith("sink:", StringComparison.Ordinal)) < minimum;
        });
        int producerOrphans = items.Count(item =>
            producers[item.ItemId].Count == 0
            && acquisitionProducers[item.ItemId].Count == 0
            && item.Kind != ResourceItemKind.Raw
            && item.ItemId is not "offense:unappraised-loot"
            && item.ItemId is not "resource:rune-dust"
            && item.ItemId is not EquipmentProgressionItemIds.LineageSeal);
        LastCoverage = new ProductionNetworkCoverageSnapshot(
            byId.Count,
            recipes.Count(value => value != null),
            producers.Sum(value => value.Value.Count)
                + acquisitionProducers.Sum(value => value.Value.Count),
            consumers.Sum(value => value.Value.Count(id =>
                !id.StartsWith("sink:", StringComparison.Ordinal))),
            producerOrphans,
            consumerOrphans,
            memo.Count == 0 ? 0 : memo.Values.Max());

        return failures
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddConsumer(
        IReadOnlyDictionary<string, HashSet<string>> consumers,
        string itemId,
        string consumerId)
    {
        if (consumers.TryGetValue(itemId, out HashSet<string> links))
        {
            links.Add(consumerId);
        }
    }

    private static void AddConsumableRequirementLinks(
        string consumerId,
        V20ContentRequirementSet requirements,
        IReadOnlyDictionary<string, HashSet<string>> consumers)
    {
        if (string.IsNullOrWhiteSpace(consumerId))
        {
            return;
        }
        foreach (V20ItemAmountRequirement requirement in
                 requirements?.items ?? new List<V20ItemAmountRequirement>())
        {
            if (requirement != null
                && requirement.consume
                && consumers.TryGetValue(
                    requirement.itemDefinitionId?.Trim() ?? string.Empty,
                    out HashSet<string> links))
            {
                links.Add(consumerId.Trim());
            }
        }
    }

    private static void ValidateSupplyValue(
        IReadOnlyDictionary<string, ResourceItemDefinitionSO> items,
        string itemId,
        float fuel,
        float nutrition,
        ICollection<string> failures)
    {
        if (!items.TryGetValue(itemId, out ResourceItemDefinitionSO item))
        {
            failures.Add($"missing facility supply item {itemId}");
            return;
        }
        if (!Mathf.Approximately(item.FuelValue, fuel)
            || !Mathf.Approximately(item.FacilityNutritionValue, nutrition))
        {
            failures.Add(
                $"{itemId}: supply values {item.FuelValue}/{item.FacilityNutritionValue}, "
                + $"expected {fuel}/{nutrition}");
        }
    }

    private static int MeasureDepth(
        string itemId,
        IReadOnlyDictionary<string, ResourceItemDefinitionSO> items,
        IReadOnlyDictionary<string, List<ProductionRecipeSO>> producers,
        IDictionary<string, int> memo,
        ISet<string> visiting)
    {
        if (memo.TryGetValue(itemId, out int cached))
        {
            return cached;
        }
        if (!items.TryGetValue(itemId, out ResourceItemDefinitionSO item)
            || item.Kind == ResourceItemKind.Raw
            || producers[itemId].All(recipe => recipe == null
                || recipe.RecipeId.StartsWith("source:", StringComparison.Ordinal)))
        {
            return 0;
        }
        if (!visiting.Add(itemId))
        {
            return 5;
        }
        int depth = 0;
        foreach (ProductionRecipeSO recipe in producers[itemId].Where(value => value != null))
        {
            int parentDepth = recipe.Inputs.Count == 0
                ? 0
                : recipe.Inputs.Max(input => input == null
                    ? 0
                    : MeasureDepth(input.ItemId, items, producers, memo, visiting));
            depth = Mathf.Max(depth, parentDepth + 1);
        }
        visiting.Remove(itemId);
        memo[itemId] = depth;
        return depth;
    }
}

public readonly struct ProductionNetworkCoverageSnapshot
{
    public ProductionNetworkCoverageSnapshot(
        int definitionCount,
        int recipeCount,
        int producerLinkCount,
        int consumerLinkCount,
        int producerOrphanCount,
        int consumerOrphanCount,
        int maximumRecipeDepth)
    {
        DefinitionCount = definitionCount;
        RecipeCount = recipeCount;
        ProducerLinkCount = producerLinkCount;
        ConsumerLinkCount = consumerLinkCount;
        ProducerOrphanCount = producerOrphanCount;
        ConsumerOrphanCount = consumerOrphanCount;
        MaximumRecipeDepth = maximumRecipeDepth;
    }

    public int DefinitionCount { get; }
    public int RecipeCount { get; }
    public int ProducerLinkCount { get; }
    public int ConsumerLinkCount { get; }
    public int ProducerOrphanCount { get; }
    public int ConsumerOrphanCount { get; }
    public int MaximumRecipeDepth { get; }
}
#endif
