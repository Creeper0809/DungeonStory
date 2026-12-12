#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using VContainer;

internal static class ConsumableSnapshotOptimizationVerifier
{
    internal const string Prefix = "Audit.ConsumableValues.";
    internal static readonly string[] Names = { Prefix + "Warm.Before", Prefix + "Warm.After", Prefix + "Cold.Before", Prefix + "Cold.After", Prefix + "Actual.Before", Prefix + "Actual.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(n => new ProfilerMarker(n)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private static readonly FieldInfo CatalogField = typeof(CharacterConsumablesApplicationPorts).GetField("catalog", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo ItemsField = typeof(CharacterConsumablesApplicationPorts).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic);
    private const string Item = "item:qa:consumable-values", Other = "item:qa:consumable-other";
    private static long consumed;

    internal const string SurvivalBeforeName = "Audit.SurvivalOverviewInputs.Before";
    internal const string SurvivalAfterName = "Audit.SurvivalOverviewInputs.After";

    internal static Action CreateSurvivalInputProbe(SurvivalFoodRuntime survival, IWorldItemStackRuntime items)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var stock = (SurvivalFoodStockRuntime)typeof(SurvivalFoodRuntime).GetField("stockRuntime", flags).GetValue(survival);
        var spoilage = (SurvivalFoodSpoilageRuntime)typeof(SurvivalFoodRuntime).GetField("spoilageRuntime", flags).GetValue(survival);
        var trackable = (Func<IEnumerable<WorldItemStackSnapshot>>)typeof(SurvivalFoodSpoilageRuntime)
            .GetMethod("GetTrackableStacks", flags).CreateDelegate(typeof(Func<IEnumerable<WorldItemStackSnapshot>>), spoilage);
        var query = (WorldItemQueryService)typeof(WorldItemStackRuntime).GetField("itemQueryService", flags).GetValue(items);
        var version = typeof(WorldItemQueryService).GetField("allStacksCacheVersion", flags);
        var before = new ProfilerMarker(SurvivalBeforeName);
        var after = new ProfilerMarker(SurvivalAfterName);
        return () =>
        {
            object savedVersion = version.GetValue(query);
            try
            {
                version.SetValue(query, int.MinValue);
                using (before.Auto()) consumed += items.GetAllStacks().Count;
                version.SetValue(query, int.MinValue);
                using (after.Auto())
                {
                    consumed += stock.GetItemValues().Count;
                    consumed += trackable().Count();
                    consumed += trackable().Count();
                }
            }
            finally { version.SetValue(query, savedVersion); }
        };
    }

    internal static Action CreateWarehouseInputProbe(SurvivalFoodRuntime survival,
        ICharacterAiWorldRegistry world, out string report)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var stock = (SurvivalFoodStockRuntime)typeof(SurvivalFoodRuntime).GetField("stockRuntime", flags).GetValue(survival);
        StockCategory[] categories = { StockCategory.Food, StockCategory.Water, StockCategory.Fuel, StockCategory.Medicine };
        var view = stock.GetWarehouses();
        int[] expected = categories.Select(stock.CountStoredStock).ToArray();
        int[] shared = categories.Select(category => stock.CountStoredStock(category, view)).ToArray();
        Require(expected.SequenceEqual(shared), "Shared warehouse view changed a category quantity.");
        typeof(SurvivalFoodRuntime).GetMethod("InvalidateOverviewCache", flags).Invoke(survival, null);
        var overview = survival.GetOverview();
        Require(new[] { overview.StoredFood, overview.StoredWater, overview.StoredFuel, overview.StoredMedicine }
            .SequenceEqual(expected), "Overview stored quantities changed after warehouse sharing.");
        var query = (PhysicalStockQuery)typeof(SurvivalFoodStockRuntime).GetField("stockQuery", flags).GetValue(stock);
        var repository = (WorldItemRepository)typeof(PhysicalStockQuery).GetField("repository", flags).GetValue(query);
        var catalog = (IDungeonItemCatalogProvider)typeof(PhysicalStockQuery).GetField("catalog", flags).GetValue(query);
        var mass = (IPhysicalItemMassQuery)typeof(PhysicalStockQuery).GetField("massQuery", flags).GetValue(query);
        var ids = view.OfType<BuildableObject>().Select(building => building.RequirePersistentInstanceId()).ToArray();
        int[] fullQuantities = categories.Select(category => (int)Math.Min(int.MaxValue,
            ids.Sum(id => (long)CountWarehouseCategoryBefore(repository, catalog, id, category)))).ToArray();
        Require(expected.SequenceEqual(fullQuantities), "Direct category read differs from original LINQ quantities.");
        VerifyWarehouseCategories(catalog, mass, categories);
        report = "PASS_WAREHOUSE_READ; categories=4; registered=" + world.Warehouses.Count
            + "; captured=" + view.Count() + "; quantities=" + string.Join(",", expected)
            + "; public/shared/overview/original=equal; positive four-category/custody/freshness/saturation/failure fixtures=PASS";
        var originalMarker = new ProfilerMarker("Audit.WarehouseCategory.Linq");
        var sharedMarker = new ProfilerMarker("Audit.WarehouseCategory.Direct");
        return () => {
            long original = 0, current = 0;
            using (originalMarker.Auto())
                foreach (var category in categories)
                    foreach (var id in ids) original += CountWarehouseCategoryBefore(repository, catalog, id, category);
            using (sharedMarker.Auto())
                foreach (var category in categories)
                    foreach (var id in ids) current += query.GetWarehouseQuantity(id, category);
            Require(original == current, "Paired warehouse category quantities disagree.");
        };
    }

    // Original query, kept only here to compare the changed filtering and saturation.
    private static int CountWarehouseCategoryBefore(WorldItemRepository repository,
        IDungeonItemCatalogProvider catalog, BuildingInstanceId warehouseId, StockCategory category)
    {
        if (!warehouseId.IsValid) throw new ArgumentException("A valid warehouse BuildingInstanceId is required.", nameof(warehouseId));
        string destination = WorldItemStackRuntime.WarehouseStorageDestinationPrefix + warehouseId.Value;
        var values = WarehouseRecordsBefore(repository, destination)
            .Where(record => catalog.GetDefinition(record.itemId).StockCategory == category)
            .Select(record => record.quantity);
        long total = 0;
        foreach (int value in values)
        {
            total += Math.Max(0, value);
            if (total >= int.MaxValue) return int.MaxValue;
        }
        return (int)total;
    }

    private static IEnumerable<WorldItemStackRecord> WarehouseRecordsBefore(WorldItemRepository repository, string destination) =>
        repository.Records.Where(record => record != null && record.quantity > 0
            && record.state == WorldItemStackState.Stored
            && string.Equals(string.IsNullOrWhiteSpace(record.sourceStorageDestinationId)
                ? record.destinationId : record.sourceStorageDestinationId, destination, StringComparison.Ordinal));

    private static void VerifyWarehouseCategories(IDungeonItemCatalogProvider catalog,
        IPhysicalItemMassQuery mass, StockCategory[] categories)
    {
        var repository = new WorldItemRepository(new GuidPersistentIdGenerator(), new DungeonRuntimeAggregateRootStore());
        var optimized = new PhysicalStockQuery(repository, catalog, mass);
        Func<BuildingInstanceId, StockCategory, int>[] queries = { optimized.GetWarehouseQuantity,
            (id, category) => optimized.GetWarehouseQuantity(new[] { id }, category),
            (id, category) => CountWarehouseCategoryBefore(repository, catalog, id, category) };
        BuildingInstanceId first = (BuildingInstanceId)"building:qa:category:first";
        BuildingInstanceId second = (BuildingInstanceId)"building:qa:category:second";
        string a = WorldItemStackRuntime.WarehouseStorageDestinationPrefix + first.Value;
        string b = WorldItemStackRuntime.WarehouseStorageDestinationPrefix + second.Value;
        foreach (var category in categories)
        {
            string item = catalog.All.First(definition => definition.StockCategory == category).ItemId;
            repository.Records.Add(new WorldItemStackRecord { itemId = item, quantity = 5,
                state = WorldItemStackState.Stored, sourceStorageDestinationId = a, destinationId = b,
                reservedQuantity = 5, forbidden = true });
            repository.Records.Add(new WorldItemStackRecord { itemId = item, quantity = 3,
                state = WorldItemStackState.Stored, destinationId = b });
            repository.Records.Add(new WorldItemStackRecord { itemId = item, quantity = 7,
                state = WorldItemStackState.Loose, destinationId = a });
            repository.Records.Add(new WorldItemStackRecord { itemId = item, quantity = -1,
                state = WorldItemStackState.Stored, destinationId = a });
        }
        foreach (var query in queries)
            foreach (var category in categories)
                Require(query(first, category) == 5
                    && query(second, category) == 3, "Warehouse category or storage-source quantity changed.");
        foreach (var category in categories)
            Require(optimized.GetWarehouseQuantity(new[] { first, second, first }, category) == 13,
                "Grouped warehouse read lost repeated input identities or selected quantities.");
        Require(optimized.GetWarehouseQuantity(Array.Empty<BuildingInstanceId>(), categories[0]) == 0,
            "Empty warehouse selection counted unrelated stock.");
        repository.Records[0].quantity = 9;
        foreach (var query in queries)
            Require(query(first, categories[0]) == 9, "Warehouse quantity reused an old total.");
        repository.Records[0].sourceStorageDestinationId = b;
        Require(optimized.GetWarehouseQuantity(new[] { first }, categories[0]) == 0
            && optimized.GetWarehouseQuantity(new[] { second }, categories[0]) == 12,
            "Grouped warehouse read retained a previous storage location.");
        repository.Records[0].sourceStorageDestinationId = a;
        repository.Records.Add(new WorldItemStackRecord { itemId = repository.Records[0].itemId,
            quantity = int.MaxValue, state = WorldItemStackState.Stored, destinationId = a });
        repository.Records.Add(new WorldItemStackRecord { itemId = "qa:missing-category-item",
            quantity = 1, state = WorldItemStackState.Stored, destinationId = a });
        foreach (var query in queries)
            Require(query(first, categories[0]) == int.MaxValue, "Warehouse saturation changed.");
        repository.Records.Add(new WorldItemStackRecord { itemId = "qa:missing-category-item",
            quantity = 1, state = WorldItemStackState.Stored, destinationId = b });
        bool laterFailure = false;
        try { optimized.GetWarehouseQuantity(new[] { first, second }, categories[0]); }
        catch (KeyNotFoundException) { laterFailure = true; }
        Require(laterFailure, "Global saturation hid a selected later warehouse failure.");
        repository.Records.RemoveAt(repository.Records.Count - 1);
        var missing = repository.Records.Last();
        repository.Records.Clear(); repository.Records.Add(missing);
        missing.destinationId = b;
        foreach (var query in queries)
        {
            Require(query(first, categories[0]) == 0, "Unrelated invalid item affected warehouse quantity.");
            bool rejected = false;
            try { query(second, categories[0]); } catch (KeyNotFoundException) { rejected = true; }
            Require(rejected, "Selected unknown item was accepted.");
            rejected = false;
            try { query(default(BuildingInstanceId), categories[0]); } catch (ArgumentException) { rejected = true; }
            Require(rejected, "Invalid warehouse identity was accepted.");
        }
    }

    internal static string VerifySurvivalReads(SurvivalFoodRuntime survival,
        IWorldItemStackRuntime items, IItemDefinitionCatalog catalog, IWildlifeSpeciesCatalogProvider species)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var stock = (SurvivalFoodStockRuntime)typeof(SurvivalFoodRuntime).GetField("stockRuntime", flags).GetValue(survival);
        var spoilage = (SurvivalFoodSpoilageRuntime)typeof(SurvivalFoodRuntime).GetField("spoilageRuntime", flags).GetValue(survival);
        typeof(SurvivalFoodRuntime).GetMethod("InvalidateOverviewCache", flags).Invoke(survival, null);
        SurvivalFoodOverview overview = survival.GetOverview();
        var state = (DungeonSurvivalSaveData)typeof(SurvivalFoodRuntime).GetProperty("state", flags).GetValue(survival);
        int warnings = spoilage.CountWarnings(state);
        Require(overview.SpoilageWarningCount == warnings
            && spoilage.ProcessAndCountWarnings(state, default) == spoilage.CountWarnings(state),
            "Combined freshness/warning read differs from the current physical authority.");
        IReadOnlyList<WorldItemStackSnapshot> full = items.GetAllStacks();
        IReadOnlyList<WorldItemConsumableSnapshot> values = stock.GetItemValues();
        Require(full.Count == values.Count, "Survival item-value read lost physical rows.");
        for (int index = 0; index < full.Count; index++)
        {
            var old = full[index]; var value = values[index];
            Require(old.StackId == value.StackId && old.ItemId == value.ItemId
                && old.Quantity == value.Quantity && old.State == value.State
                && old.Forbidden == value.Forbidden && old.Contamination == value.Contamination
                && old.WasteOrigin == value.WasteOrigin, "Survival count inputs differ from full snapshots.");
        }
        foreach (StockCategory category in new[] { StockCategory.Food, StockCategory.Water })
        {
            long expected = 0;
            foreach (var stack in full)
                if (stack.Quantity > 0 && !stack.Forbidden && stack.Contamination <= 0.01f
                    && catalog.TryGet((ItemDefinitionId)stack.ItemId, out var definition)
                    && definition.StockCategory == category
                    && stack.State != WorldItemStackState.Stored && stack.State != WorldItemStackState.Carried)
                    expected = Math.Min(int.MaxValue, expected + stack.Quantity);
            Require(stock.CountLooseStock(category, values) == expected
                && stock.CountLooseStock(category) == expected
                && (category == StockCategory.Food ? overview.LooseFood : overview.LooseWater) == expected,
                "Survival overview or direct loose-stock count changed.");
        }
        int carcasses = 0, pendingFood = 0;
        foreach (var stack in full)
            if (WildlifeItemDefinitions.TryGetSpeciesIdFromCarcass(stack.ItemId, out string speciesId))
            {
                carcasses++;
                if (species.TryGetSpecies(speciesId, out var definition))
                    foreach (var yieldItem in definition.ButcherYields)
                        if (yieldItem != null && catalog.TryGet((ItemDefinitionId)yieldItem.itemId, out var item)
                            && item.StockCategory == StockCategory.Food) pendingFood += yieldItem.amount;
            }
        Require(overview.CarcassCount == carcasses && overview.ButcherPendingFood == pendingFood,
            "Carcass count or pending-food yield changed.");
        int rot = full.Count(stack => !stack.Forbidden && stack.State != WorldItemStackState.Carried
            && (stack.IsWaste || stack.ItemId.StartsWith("waste:", StringComparison.Ordinal)
                || stack.ItemId == WildlifeItemDefinitions.RotItemId));
        Require(spoilage.CountLooseRotStacks(values) == rot, "Waste flags or rot count changed.");
        bool Trackable(WorldItemStackSnapshot stack) => stack.State != WorldItemStackState.Carried
            && catalog.TryGet((ItemDefinitionId)stack.ItemId, out var item) && item != null
            && item.StockCategory == StockCategory.Food && item.TryGetFeature(out FoodItemFeature food)
            && food.freshnessSeconds > 0f;
        var expectedFood = full.Where(Trackable).ToArray();
        var actualFood = ((IEnumerable<WorldItemStackSnapshot>)typeof(SurvivalFoodSpoilageRuntime)
            .GetMethod("GetTrackableStacks", flags).Invoke(spoilage, null)).ToArray();
        Require(expectedFood.Select(v => v.StackId).SequenceEqual(actualFood.Select(v => v.StackId))
            && JsonConvert.SerializeObject(expectedFood.Select(v => v.Components))
                == JsonConvert.SerializeObject(actualFood.Select(v => v.Components)),
            "Filtered spoilage inputs changed physical freshness/custody components.");
        int warningBoundaries = actualFood.Length == 0 ? 0 : VerifyWarningRefreshBoundary(stock, catalog, actualFood[0]);
        return $"PASS_SURVIVAL_VALUE_READS; rows={values.Count}; loose food/water, carcass/yield, waste flags/rot and perishable component inputs=legacy; warnings={warnings}; trackable={actualFood.Length}; warningBoundaries={warningBoundaries}";
    }

    internal static int VerifyStockCategoryFallback()
    {
        using var fixture = Fixture.Prepared(6);
        foreach (var record in fixture.Repository.Records)
        {
            record.state = WorldItemStackState.Loose;
            record.destinationId = string.Empty;
            record.reservedQuantity = 0;
            record.forbidden = false;
        }
        var result = new List<WorldItemStockCandidate>();
        fixture.Query.CopyAvailableStockCandidates(StockCategory.General, result);
        Require(result.Count == 6, "Legacy catalog category lookup lost candidates.");
        fixture.Query.CopyAvailableStockCandidates(StockCategory.Water, result);
        Require(result.Count == 0, "Legacy catalog category lookup retained another category.");
        var legacy = (IDungeonItemCatalogProvider)typeof(WorldItemQueryService)
            .GetField("catalogProvider", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture.Query);
        Require(legacy.TryGetStockCategory(Item, out var category) && category == StockCategory.General,
            "Legacy Try category lookup lost a known item.");
        Require(!legacy.TryGetStockCategory("item:missing", out category) && category == default,
            "Legacy Try category lookup changed a missing item.");
        fixture.Repository.Records[0].quantity = 0;
        fixture.Repository.Records[1].forbidden = true;
        fixture.Query.CopyAvailableStockCandidates(StockCategory.General, result);
        Require(result.Count == 4, "Category lookup retained unavailable stock.");
        fixture.Repository.Records[2].itemId = "item:missing";
        bool rejected = false;
        try { fixture.Query.CopyAvailableStockCandidates(StockCategory.Water, result); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "Category lookup hid a missing item definition.");
        return 6;
    }

    internal static object VerifyWarehouseCategoryProjection(SurvivalFoodRuntime survival,
        ICharacterAiWorldRegistry world, bool groupWarehouses = false)
    {
        CreateWarehouseInputProbe(survival, world, out string regression);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var stock = (SurvivalFoodStockRuntime)typeof(SurvivalFoodRuntime).GetField("stockRuntime", flags).GetValue(survival);
        var query = (PhysicalStockQuery)typeof(SurvivalFoodStockRuntime).GetField("stockQuery", flags).GetValue(stock);
        var repository = (WorldItemRepository)typeof(PhysicalStockQuery).GetField("repository", flags).GetValue(query);
        var catalog = (IDungeonItemCatalogProvider)typeof(PhysicalStockQuery).GetField("catalog", flags).GetValue(query);
        var mass = (IPhysicalItemMassQuery)typeof(PhysicalStockQuery).GetField("massQuery", flags).GetValue(query);
        // The same quantity algorithm, with the old full-definition category read.
        var original = new PhysicalStockQuery(repository, new FullDefinitionCatalog(catalog), mass);
        var warehouses = stock.GetWarehouses();
        var ids = warehouses.OfType<BuildableObject>()
            .Select(building => building.RequirePersistentInstanceId()).ToArray();
        var categories = (StockCategory[])Enum.GetValues(typeof(StockCategory));
        foreach (var id in ids)
            foreach (var category in categories)
                Require(original.GetWarehouseQuantity(id, category) == query.GetWarehouseQuantity(id, category),
                    "Category-only warehouse quantity changed.");
        foreach (var category in categories)
            Require(stock.CountStoredStock(category, warehouses) == (int)Math.Min(int.MaxValue,
                ids.Sum(id => (long)query.GetWarehouseQuantity(id, category))),
                "Actual survival warehouse aggregation differs from scalar quantities.");
        for (int warmup = 0; warmup < 3; warmup++) { Sample(false); Sample(true); }
        var pairs = new List<object>();
        for (int pair = 0; pair < 6; pair++)
        {
            double beforeMs, afterMs;
            if ((pair & 1) == 0) { beforeMs = Sample(false); afterMs = Sample(true); }
            else { afterMs = Sample(true); beforeMs = Sample(false); }
            pairs.Add(new { pair, beforeMs, afterMs });
        }
        return new { passed = true, regression, groupWarehouses, warehouses = ids.Length, categories = categories.Length,
            rawRecords = repository.Records.Count, repeats = 16, pairs, allocationMeasured = false,
            scope = groupWarehouses
                ? "Same paused-world: current scalar category reads versus actual survival grouped aggregation. Includes grouping construction; no frame-time claim."
                : "Same paused-world quantity algorithm; full DTO versus category-only catalog. No frame-time claim." };

        double Sample(bool optimized)
        {
            PhysicalStockQuery target = groupWarehouses || optimized ? query : original;
            var watch = Stopwatch.StartNew();
            long total = 0;
            for (int repeat = 0; repeat < 16; repeat++)
                foreach (var category in categories)
                {
                    if (groupWarehouses && optimized)
                        total += stock.CountStoredStock(category, warehouses);
                    else
                    {
                        long categoryTotal = 0;
                        foreach (var id in ids)
                            categoryTotal = Math.Min(int.MaxValue, categoryTotal + target.GetWarehouseQuantity(id, category));
                        total += categoryTotal;
                    }
                }
            watch.Stop();
            consumed += total;
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    private sealed class FullDefinitionCatalog : IDungeonItemCatalogProvider
    {
        private readonly IDungeonItemCatalogProvider source;
        internal FullDefinitionCatalog(IDungeonItemCatalogProvider source) { this.source = source; }
        public IReadOnlyList<DungeonItemDefinition> All => source.All;
        public DungeonItemDefinition GetDefinition(string id) => source.GetDefinition(id);
        public bool TryGetDefinition(string id, out DungeonItemDefinition definition) => source.TryGetDefinition(id, out definition);
    }

    internal static int VerifyItemQualifiedAny()
    {
        using var fixture = Fixture.Prepared(12);
        int projected = 0;
        Require(!fixture.Query.AnyConsumableSnapshot(Item, stack =>
        {
            Require(stack.ItemId == Item, "Qualified stock read projected another item.");
            projected++;
            return false;
        }) && projected == 8, "Qualified stock read missed matching records.");
        int first = 0;
        Require(fixture.Query.AnyConsumableSnapshot(Item, _ => ++first == 1) && first == 1,
            "Qualified existence read did not stop at the first match.");
        Require(!fixture.Query.AnyConsumableSnapshot("item:missing", _ =>
            throw new InvalidOperationException("Missing item was projected.")),
            "Missing item reported available.");
        fixture.Repository.Records[1].quantity = 0;
        fixture.Repository.Records[2].itemId = Other;
        projected = 0;
        fixture.Query.AnyConsumableSnapshot(Item, _ => { projected++; return false; });
        Require(projected == 6, "Qualified stock read retained a removed or retyped record.");
        int unfiltered = 0;
        fixture.Query.AnyConsumableSnapshot(_ => { unfiltered++; return false; });
        Require(unfiltered == 11, "Unqualified stock query changed.");
        return 5;
    }

    internal static JObject VerifyControlled(bool includeTailCpu = true)
    {
        using var f = new Fixture(); int comparisons = 0, errors = 0, fullReadErrors = 0;
        foreach (WorldItemStackState state in Enum.GetValues(typeof(WorldItemStackState)))
            foreach (int quantity in new[] { -1, 0, 1, 5 })
                f.Repository.Records.Add(Record(f.Repository.Records.Count, quantity, state));
        foreach (double number in new[] { -0d, 0d, -1d, 1d, double.Epsilon, double.MaxValue, double.MinValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var record = Record(f.Repository.Records.Count, 2, WorldItemStackState.Stored);
            record.components = Components(number); f.Repository.Records.Add(record);
        }
        f.Repository.Records.Add(null);
        var nullComponents = Record(2000, 1, WorldItemStackState.Loose); nullComponents.components = null; f.Repository.Records.Add(nullComponents);
        var wrongKind = Record(2001, 1, WorldItemStackState.Carried);
        wrongKind.components = new() { new() { componentTypeId = ItemInstanceComponentIds.Freshness, values = new() {
            new() { key = "remaining-seconds", kind = ItemStateValueKind.Integer, integerValue = 44 },
            new() { key = "remaining-seconds", kind = ItemStateValueKind.Decimal, decimalValue = 55 },
            new() { key = "preserved", kind = ItemStateValueKind.String, stringValue = "true" },
            new() { key = "preserved", kind = ItemStateValueKind.Boolean, booleanValue = true } } },
            Components(999)[1] };
        f.Repository.Records.Add(wrongKind);
        var nullValues = Record(2002, 1, WorldItemStackState.Stored); nullValues.components = new() { new() { componentTypeId = ItemInstanceComponentIds.Freshness, values = null } }; f.Repository.Records.Add(nullValues);
        var duplicate = Record(2003, 2, WorldItemStackState.Stored); duplicate.stackId = f.Repository.Records[2].stackId; f.Repository.Records.Insert(0, duplicate);
        f.Repository.MarkChanged(); Compare(f); Compare(f);
        foreach (float number in new[] { -0f, 0f, -10f, 1f, float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        { f.Food.freshnessSeconds = number; f.Food.preserved = !f.Food.preserved; Compare(f); }
        f.Food.freshnessSeconds = 100f;
        f.MissingDefinition = true; Compare(f); f.MissingDefinition = false;
        f.NullDefinition = true; Compare(f); f.NullDefinition = false;
        var first = f.Repository.Records.First(r => r != null && r.quantity > 0);
        foreach (int reserved in new[] { -5, 0, 1, 1000 })
        { first.reservedQuantity = reserved; first.forbidden = !first.forbidden; first.destinationId = " carried:changed "; f.Repository.MarkChanged(); Compare(f); }
        first.components = Components(11); f.Repository.MarkChanged(); Compare(f);
        first.components[1].values[1].decimalValue = 12; f.Repository.MarkChanged(); Compare(f);
        var held = f.Query.GetConsumableSnapshots().ToArray(); string before = View(f.After());
        var publicCopy = f.Query.GetAllStacks(); var changed = publicCopy.First(s => s.Components.Count > 0);
        changed.Quantity = 99999; changed.Components[0].values?.Clear();
        if (held.Length > 0) held[0] = default;
        Require(before == View(f.After()), "Returned public tree/value rows leaked into owner cache.");
        foreach (var field in typeof(WorldItemConsumableSnapshot).GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
            Require(field.FieldType.IsValueType || field.FieldType == typeof(string), "Projection exposes a mutable reference: " + field.Name);
        foreach (bool mass in new[] { false, true })
        {
            f.ErrorItem = Other; f.MassError = mass; f.Error = new InvalidOperationException("qa:unrelated-consumable-" + mass);
            f.Repository.MarkChanged();
            Require(!Capture(f.After).StartsWith("error:"), "Scalar read accessed unrelated display/mass authority.");
            Exception fullError = null;
            try { f.Query.GetAllStacks(); } catch (Exception caught) { fullError = caught; }
            Require(ReferenceEquals(fullError, f.Error), "Full item read lost display/mass authority failure.");
            fullReadErrors++;
            f.ErrorItem = null; Compare(f);
        }
        // Catalog callbacks see values captured before those callbacks, as in the old full clone.
        using (var a = Fixture.Prepared(8)) using (var b = Fixture.Prepared(8))
        {
            a.OnLookup = () => Mutate(a); b.OnLookup = () => Mutate(b);
            string expected = View(a.Before()), actual = View(b.After());
            Require(expected == actual && JsonConvert.SerializeObject(a.Repository.Records) == JsonConvert.SerializeObject(b.Repository.Records), "Catalog callback changed value capture timing."); comparisons++;
            void Mutate(Fixture fixture)
            { fixture.Repository.Records.Last().components = Components(2); fixture.Repository.Records.Last().forbidden = true; fixture.Repository.MarkChanged(); fixture.OnLookup = null; }
        }
        using (var a = Fixture.Prepared(8)) using (var b = Fixture.Prepared(8))
        {
            var error = new InvalidOperationException("qa:consumable-catalog-lookup"); a.LookupError = b.LookupError = error;
            Require(Capture(a.Before) == Capture(b.After), "Adapter catalog failure changed."); comparisons++; errors++;
        }
        // The original single-unit verifier already exercises the same root store staging API.
        var live = f.Repository.Records; RootBoundary(f.Roots, "BeginRestoreStaging");
        var candidate = new WorldItemRepositoryState { ItemStackVersion = f.Repository.ItemStackVersion + 1 };
        candidate.Records.Add(Record(9000, 1, WorldItemStackState.Loose)); f.Roots.Replace(candidate); Compare(f);
        RootBoundary(f.Roots, "DiscardRestoreStaging"); Compare(f); Require(ReferenceEquals(live, f.Repository.Records), "Discard lost live rows.");
        RootBoundary(f.Roots, "BeginRestoreStaging"); candidate = new() { ItemStackVersion = f.Repository.ItemStackVersion + 2 };
        candidate.Records.Add(Record(9001, 1, WorldItemStackState.Stored)); f.Roots.Replace(candidate); Compare(f);
        RootBoundary(f.Roots, "PublishRestoreStaging"); Compare(f); Require(ReferenceEquals(candidate.Records, f.Repository.Records), "Publish lost candidate rows.");
        return new JObject { ["status"] = "PASS_CONSUMABLE_VALUE_SNAPSHOT_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = errors,
            ["all_dto_fields_float_bits_and_stable_order_equal"] = true, ["first_component_first_key_wrong_kind_preserved"] = true,
            ["food_definition_changes_without_item_revision_visible"] = true, ["catalog_callbacks_and_mapper_failure_preserved"] = true,
            ["public_and_value_results_detached"] = true, ["full_read_authority_failures"] = fullReadErrors,
            ["revision_and_restore_boundaries"] = true, ["tail_cpu"] = includeTailCpu ? TailCpu() : new JArray(), ["allocationMeasured"] = false };
        void Compare(Fixture fixture)
        {
            string owner = JsonConvert.SerializeObject(fixture.Repository.Records); int version = fixture.Repository.ItemStackVersion;
            fixture.Calls.Clear(); string expected = Capture(fixture.Before);
            fixture.Calls.Clear(); string actual = Capture(fixture.After);
            Require(expected == actual, "Consumable projection output/bits changed.");
            Require(owner == JsonConvert.SerializeObject(fixture.Repository.Records) && version == fixture.Repository.ItemStackVersion, "Read changed its repository owner.");
            comparisons++; if (expected.StartsWith("error:")) errors++;
        }
    }

    internal static JObject VerifyActual(IObjectResolver services, IReadOnlyList<CharacterActor> actors, bool includeExtendedRegression = true)
    {
        var ports = services.Resolve<ICharacterConsumablesInventoryPort>() as CharacterConsumablesApplicationPorts;
        Require(ports != null, "Actual consumable ports unavailable.");
        var items = (IWorldItemStackRuntime)ItemsField.GetValue(ports); var catalog = (IItemDefinitionCatalog)CatalogField.GetValue(ports);
        Require(items is IWorldItemConsumableSnapshotQuery, "Actual item owner lacks value read.");
        var reference = new ConsumablePortB58Reference(catalog, items);
        var runtime = items as WorldItemStackRuntime; Require(runtime != null, "Actual physical owner type changed."); string owner = JsonConvert.SerializeObject(runtime.Capture());
        Require(View(reference.GetAllStacks()) == View(ports.GetAllStacks()), "Actual full consumable output differed.");
        int requestChecks = 0;
        var legacyMethod = typeof(HarnessSingleSnapshotVerifier).GetMethod("LegacyRuntime", BindingFlags.Static | BindingFlags.NonPublic);
        var legacy = (IWorldItemStackRuntime)legacyMethod.Invoke(null, new object[] { items });
        Require(legacy is not IWorldItemConsumableSnapshotQuery, "Legacy port unexpectedly exposes value read.");
        foreach (var actor in actors.Take(2))
        {
            var ability = AbilityUseSubstance.Ensure(actor); if (ability == null) continue;
            ability.CanStart(out _); // original polling can initialize substance state; warm before the equality check.
            string expected;
            try { ItemsField.SetValue(ports, legacy); expected = Request(ability); }
            finally { ItemsField.SetValue(ports, items); }
            Require(expected == Request(ability), "Actual automatic-use request differed with legacy/value reads."); requestChecks++;
        }
        Require(owner == JsonConvert.SerializeObject(runtime.Capture()), "Actual query/AI polling changed physical owner.");
        var result = VerifyControlled(includeExtendedRegression); result["status"] = "PASS_CONSUMABLE_VALUE_SNAPSHOT_ACTUAL";
        if (includeExtendedRegression)
            result["substance_v8_transaction"] = SurvivalDebugScenarios.RunSubstanceV8PendingOutboxFocused();
        result["extended_transaction_and_tail_cpu_run"] = includeExtendedRegression;
        result["actual_rows"] = ports.GetAllStacks().Count; result["actual_request_checks"] = requestChecks;
        result["actual_physical_owner_unchanged"] = true; result["actual_full_output_equal"] = true;
        return result;
    }

    internal static Action CreateRawProbe(IObjectResolver services)
    {
        var ports = (CharacterConsumablesApplicationPorts)services.Resolve<ICharacterConsumablesInventoryPort>();
        var reference = new ConsumablePortB58Reference((IItemDefinitionCatalog)CatalogField.GetValue(ports), (IWorldItemStackRuntime)ItemsField.GetValue(ports));
        bool reverse = false;
        return () => {
            Fixture[][] cold; Fixture warm;
            using (Setup.Auto())
            {
                warm = Fixture.Prepared(128);
                warm.Before(); warm.After(); reference.GetAllStacks(); ports.GetAllStacks();
                cold = Enumerable.Range(0, 2).Select(_ => Enumerable.Range(0, 5).Select(i => Fixture.Prepared(128)).ToArray()).ToArray();
            }
            try
            {
                for (int shape = 0; shape < 3; shape++)
                {
                    if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                    void Run(bool current)
                    {
                        using (Markers[shape * 2 + (current ? 1 : 0)].Auto())
                            for (int i = 0; i < 5; i++)
                                Consume(shape == 2 ? current ? ports.GetAllStacks() : reference.GetAllStacks()
                                    : shape == 1 ? current ? cold[1][i].After() : cold[0][i].Before()
                                    : current ? warm.After() : warm.Before());
                    }
                }
            }
            finally { using (Setup.Auto()) { warm.Dispose(); foreach (var group in cold) foreach (var fixture in group) fixture.Dispose(); } }
            reverse = !reverse;
        };
    }

    private static JArray TailCpu()
    {
        using var f = Fixture.Prepared(128); f.Trace = false; var rows = new JArray();
        for (int warm = 0; warm < 64; warm++) { Consume(f.Before()); Consume(f.After()); }
        for (int pair = 0; pair < 512; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
            Consume(current ? f.After() : f.Before()); long elapsed = Stopwatch.GetTimestamp() - start;
            rows.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "values" : "b58", ["calls"] = 1,
                ["ms"] = elapsed * 1000.0 / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
        }
        return rows;
    }
    private static string Request(AbilityUseSubstance ability)
    { bool allowed = ability.CanStart(out var request); return JsonConvert.SerializeObject(new { allowed, request.SubstanceId, request.ItemId,
        request.DisplayName, useClass = (int)request.UseClass, urgency = BitConverter.SingleToInt32Bits(request.Urgency), request.MedicalContext, request.CombatContext, request.Reason, request.IsValid }); }
    private static string View(IReadOnlyList<CharacterConsumablesStackSnapshot> rows) => JsonConvert.SerializeObject(rows.Select(r => new {
        id = r.StackId.Value, item = r.ItemId.Value, r.Quantity, r.ReservedQuantity, r.AvailableQuantity, state = (int)r.State,
        r.DestinationId, r.Forbidden, contamination = BitConverter.SingleToInt32Bits(r.Contamination), freshness = BitConverter.SingleToInt32Bits(r.Freshness01),
        remaining = BitConverter.SingleToInt32Bits(r.RemainingFreshnessSeconds), r.Preserved, x = r.Position.x, y = r.Position.y }));
    private static string Capture(Func<IReadOnlyList<CharacterConsumablesStackSnapshot>> run)
    { try { return "value:" + View(run()); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + error.Message; } }
    private static void Consume(IReadOnlyList<CharacterConsumablesStackSnapshot> rows)
    { consumed += rows.Count; if (rows.Count > 0) consumed += rows[0].Quantity + BitConverter.SingleToInt32Bits(rows[rows.Count - 1].Freshness01); }
    private static void RootBoundary(DungeonRuntimeAggregateRootStore roots, string name) => typeof(DungeonRuntimeAggregateRootStore).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(roots, null);
    private static List<ItemInstanceComponentSaveData> Components(double value) => new() { null, new() { componentTypeId = " " + ItemInstanceComponentIds.Freshness + " ", schemaVersion = 0,
        values = new() { null, new() { key = " remaining-seconds ", kind = ItemStateValueKind.Decimal, decimalValue = value },
            new() { key = "preserved", kind = ItemStateValueKind.Boolean, booleanValue = true }, new() { key = "remaining-seconds", kind = ItemStateValueKind.Decimal, decimalValue = 123 } } },
        new() { componentTypeId = "qa:unused", values = Enumerable.Range(0, 8).Select(i => new ItemStateValueSaveData { key = "field:" + i, kind = ItemStateValueKind.String, stringValue = new string('x', 48) }).ToList() } };
    private static WorldItemStackRecord Record(int index, int quantity, WorldItemStackState state) => new() {
        stackId = index % 9 == 0 ? "same" : "qa:consumable:" + index, itemInstanceId = "instance:" + index, itemId = index % 3 == 0 ? Other : Item,
        quantity = quantity, reservedQuantity = index % 4, state = state, forbidden = (index & 1) == 0,
        destinationId = " destination ", position = new Vector2Int(index % 7, index % 11), contamination = index % 100, components = Components(index + .5) };
    private sealed class Fixture : IDisposable
    {
        internal readonly DungeonRuntimeAggregateRootStore Roots = new(); internal readonly WorldItemRepository Repository;
        internal readonly WorldItemQueryService Query; internal readonly ConsumableWorldQueryB58Reference Reference;
        internal readonly List<string> Calls = new(); internal bool Trace = true, MassError, MissingDefinition, NullDefinition; internal string ErrorItem; internal Exception Error, LookupError; internal Action OnLookup;
        internal readonly ItemDefinitionSO SourceFood, FoodObject; internal readonly FoodItemFeature Food;
        private readonly string sourceFoodJson;
        private readonly Func<WorldItemStackSnapshot, CharacterConsumablesStackSnapshot> oldMap;
        private readonly Func<WorldItemConsumableSnapshot, CharacterConsumablesStackSnapshot> newMap;
        internal Fixture()
        {
            SourceFood = AssetDatabase.FindAssets("t:ItemDefinitionSO", new[] { "Assets/Resources/SO" }).Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>).First(item => item != null && item.TryGetFeature(out FoodItemFeature _));
            FoodObject = UnityEngine.Object.Instantiate(SourceFood); FoodObject.TryGetFeature(out FoodItemFeature food); Food = food;
            SourceFood.TryGetFeature(out FoodItemFeature sourceFeature); Require(!ReferenceEquals(Food, sourceFeature), "Fixture clone shares its authored food feature.");
            sourceFoodJson = JsonUtility.ToJson(SourceFood);
            Repository = new WorldItemRepository(new GuidPersistentIdGenerator(), Roots); var world = new WorldCatalog(this); var mass = new Mass(this); var catalog = new Catalog(this);
            Query = new(world, mass, Repository, EditorNullItemMarkerPresenter.Instance); Reference = new(world, mass, Repository, EditorNullItemMarkerPresenter.Instance);
            var oldPort = new ConsumablePortB58Reference(catalog, null);
            oldMap = (Func<WorldItemStackSnapshot, CharacterConsumablesStackSnapshot>)typeof(ConsumablePortB58Reference).GetMethod("ToSnapshot", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Func<WorldItemStackSnapshot, CharacterConsumablesStackSnapshot>), oldPort);
            // Pure mapper fixture only; actual scene validation below uses fully constructed ports.
            var port = (CharacterConsumablesApplicationPorts)FormatterServices.GetUninitializedObject(typeof(CharacterConsumablesApplicationPorts)); CatalogField.SetValue(port, catalog);
            newMap = (Func<WorldItemConsumableSnapshot, CharacterConsumablesStackSnapshot>)typeof(CharacterConsumablesApplicationPorts).GetMethod("ToSnapshot", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(WorldItemConsumableSnapshot) }, null).CreateDelegate(typeof(Func<WorldItemConsumableSnapshot, CharacterConsumablesStackSnapshot>), port);
        }
        internal static Fixture Prepared(int count) { var f = new Fixture { Trace = false }; for (int i = 0; i < count; i++) f.Repository.Records.Add(Record(i, 2, WorldItemStackState.Stored)); return f; }
        internal IReadOnlyList<CharacterConsumablesStackSnapshot> Before() => Reference.GetAllStacks().Where(s => s != null).Select(oldMap).OrderBy(s => s.StackId.Value, StringComparer.Ordinal).ToArray();
        internal IReadOnlyList<CharacterConsumablesStackSnapshot> After() => Query.GetConsumableSnapshots().Select(newMap).OrderBy(s => s.StackId.Value, StringComparer.Ordinal).ToArray();
        public void Dispose() { Require(sourceFoodJson == JsonUtility.ToJson(SourceFood), "Fixture changed its authored source food."); if (FoodObject != null) UnityEngine.Object.DestroyImmediate(FoodObject); }
        private sealed class WorldCatalog : IDungeonItemCatalogProvider
        {
            private readonly Fixture f; private readonly DungeonItemDefinition[] rows = { new(Item, "Item", "", StockCategory.General, 1, null, 1f, 75), new(Other, "Other", "", StockCategory.General, 1, null, 1f, 75) };
            internal WorldCatalog(Fixture f) { this.f = f; } public IReadOnlyList<DungeonItemDefinition> All => rows;
            public DungeonItemDefinition GetDefinition(string id) { if (f.Trace) f.Calls.Add("world:" + id); if (id == f.ErrorItem && !f.MassError) throw f.Error; return rows.Single(r => r.ItemId == id); }
            public bool TryGetDefinition(string id, out DungeonItemDefinition value) { value = rows.FirstOrDefault(r => r.ItemId == id); return value != null; }
        }
        private sealed class Mass : IPhysicalItemMassQuery
        {
            private readonly Fixture f; internal Mass(Fixture f) { this.f = f; } public long AuthorityRevision => 0;
            public PhysicalMassGrams GetDefinitionUnitMass(ItemDefinitionId id) { if (f.Trace) f.Calls.Add("mass:" + id.Value); if (id.Value == f.ErrorItem && f.MassError) throw f.Error; return new(1000); }
            public PhysicalMassGrams GetPreparedStackUnitMass(PhysicalItemMassSubject s) => throw new NotSupportedException();
            public PhysicalMassGrams GetStackUnitMass(ItemDefinitionId id, PhysicalItemMassSubject s) => throw new NotSupportedException();
            public PhysicalMassGrams GetStackTotalMass(PhysicalItemLotSnapshot lot) => throw new NotSupportedException();
            public PhysicalMassGrams GetQuantityMass(ItemDefinitionId id, PhysicalItemMassSubject s, int quantity) => throw new NotSupportedException();
        }
        private sealed class Catalog : IItemDefinitionCatalog
        {
            private readonly Fixture f; internal Catalog(Fixture f) { this.f = f; } public IReadOnlyList<ItemDefinitionSO> All => new[] { f.FoodObject };
            public bool TryGet(ItemDefinitionId id, out ItemDefinitionSO value) { if (f.Trace) f.Calls.Add("adapter:" + id.Value); if (f.LookupError != null) throw f.LookupError; f.OnLookup?.Invoke(); value = f.MissingDefinition || f.NullDefinition ? null : f.FoodObject; return !f.MissingDefinition; }
            public ItemDefinitionSO GetRequired(ItemDefinitionId id) { TryGet(id, out var item); return item; }
            public IReadOnlyList<string> Validate() => Array.Empty<string>();
        }
    }
    private static int VerifyWarningRefreshBoundary(SurvivalFoodStockRuntime stock,
        IItemDefinitionCatalog catalog, WorldItemStackSnapshot sample)
    {
        var seed = sample.Clone();
        seed.StackId = "qa:warning-seed";
        seed.Components = Array.Empty<ItemInstanceComponentSaveData>();
        var added = sample.Clone();
        added.StackId = "qa:warning-added";
        added.Contamination = 1f;
        added.Components = new[] { FoodFreshnessComponentCodec.Create(30d, false) };
        var rows = new List<WorldItemStackSnapshot> { seed };
        bool reject = true, published = false;
        var items = DispatchProxy.Create<IWorldItemStackRuntime, SpoilageWarningReadProxy>();
        var control = (SpoilageWarningReadProxy)(object)items;
        control.Read = matches => rows.Where(row => matches(row.ItemId, row.ItemInstanceId))
            .Select(row => row.Clone()).ToArray();
        control.Call = (method, args) => {
            if (method.Name != nameof(IWorldItemStackRuntime.TrySetFoodFreshness))
                throw new NotSupportedException(method.Name);
            if (reject) { args[3] = "qa:freshness-rejected"; return false; }
            rows.Single(row => row.StackId == (string)args[0]).Components =
                new[] { FoodFreshnessComponentCodec.Create((double)args[1], (bool)args[2]) };
            if (!published) { rows.Add(added); published = true; }
            args[3] = string.Empty;
            return true;
        };
        var spoilage = new SurvivalFoodSpoilageRuntime(items, catalog, stock);
        var state = new DungeonSurvivalSaveData();
        bool failed = false;
        try { spoilage.ProcessAndCountWarnings(state, default); }
        catch (InvalidOperationException error) when (error.Message.Contains("qa:freshness-rejected"))
        { failed = true; }
        Require(failed && rows.Count == 1 && seed.Components.Count == 0,
            "Freshness write failure was hidden or changed the controlled owner.");
        reject = false;
        int expected = spoilage.ProcessAndCountWarnings(state, default);
        Require(rows.Count == 2 && expected > 0 && expected == spoilage.CountWarnings(state),
            "Warnings did not observe the owner's successful write callback.");
        Require(spoilage.ProcessAndCountWarnings(state, default) == expected && rows.Count == 2,
            "Read-only freshness refresh changed the final warning result.");
        return 3;
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}

// Controlled item command/read adapter for the freshness mutation boundary.
public class SpoilageWarningReadProxy : DispatchProxy, IWorldItemFilteredSnapshotQuery
{
    public Func<MethodInfo, object[], object> Call;
    public Func<Func<string, string, bool>, IReadOnlyList<WorldItemStackSnapshot>> Read;
    protected override object Invoke(MethodInfo method, object[] args) => Call(method, args);
    IReadOnlyList<WorldItemStackSnapshot> IWorldItemFilteredSnapshotQuery.GetFilteredSnapshots(
        Func<string, string, bool> matches) => Read(matches);
}
#endif
