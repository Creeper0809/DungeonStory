#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

public static class PhysicalStockQuantityOptimizationVerifier
{
    public static string Verify(IDungeonItemCatalogProvider catalog, IPhysicalItemMassQuery mass)
    {
        var roots = new DungeonRuntimeAggregateRootStore();
        var repository = new WorldItemRepository(new GuidPersistentIdGenerator(), roots);
        var query = new PhysicalStockQuery(repository, catalog, mass);
        var legacy = new LegacyStock(repository, catalog, mass);
        int comparisons = 0, failures = 0;
        WorldItemStackRecord Record(string item, int quantity, WorldItemStackState state, string destination) => new()
        {
            stackId = "qa:scalar:" + repository.Records.Count,
            itemId = item, quantity = quantity, state = state, destinationId = destination,
            reservedQuantity = quantity, forbidden = true, sourceStorageDestinationId = "different-source"
        };
        foreach (WorldItemStackState state in Enum.GetValues(typeof(WorldItemStackState)))
            foreach (int quantity in new[] { -1, 0, 3 })
                foreach (string item in new[] { "material:lumber", "material:cave-silk" })
                    foreach (string destination in new[] { "", "a", "b" })
                        repository.Records.Add(Record(item, quantity, state, destination));
        repository.Records.Add(null);

        void Compare(string item, string destination)
        {
            string before = JsonConvert.SerializeObject(repository.Records);
            int version = repository.ItemStackVersion;
            foreach (bool delivered in new[] { true, false })
            {
                string expected = Outcome(() => CountLegacy(legacy, item, destination, delivered));
                string actual = Outcome(() => delivered ? query.CountFacilityBufferQuantity(item, destination)
                    : query.CountLooseOrStoredQuantityExcludingDestination(item, destination));
                Require(expected == actual, $"Stock scalar mismatch {item}/{destination}/{delivered}: {expected} != {actual}");
                comparisons++;
                if (!expected.StartsWith("value=", StringComparison.Ordinal)) failures++;
            }
            Require(version == repository.ItemStackVersion && before == JsonConvert.SerializeObject(repository.Records),
                "Stock scalar modified physical authority.");
        }
        void Matrix()
        {
            foreach (string item in new[] { null, "", " material:lumber ", "material:lumber", "material:cave-silk", "MATERIAL:LUMBER", "qa:missing" })
                foreach (string destination in new[] { null, "", " ", "a", " a ", "b", "missing" })
                    Compare(item, destination);
        }
        Matrix();
        var changed = repository.Records.First(value => value?.quantity > 0);
        changed.quantity = 19; changed.state = WorldItemStackState.Stored; changed.destinationId = "b";
        Matrix();
        changed.quantity = 0; Matrix(); // A consume/remove boundary must not reuse prior totals.

        void Fault(WorldItemStackRecord bad)
        {
            repository.Records.Clear();
            repository.Records.Add(Record("material:lumber", int.MaxValue, WorldItemStackState.Loose, "a"));
            repository.Records.Add(Record("material:lumber", 1, WorldItemStackState.Loose, "a"));
            string expectedDelivered = Outcome(() => CountLegacy(legacy, "material:lumber", "a", true));
            string expectedLoose = Outcome(() => CountLegacy(legacy, "material:lumber", "elsewhere", false));
            if (bad != null) repository.Records.Add(bad);
            string actualDelivered = Outcome(() => query.CountFacilityBufferQuantity("material:lumber", "a"));
            string actualLoose = Outcome(() => query.CountLooseOrStoredQuantityExcludingDestination("material:lumber", "elsewhere"));
            Require(actualDelivered == expectedDelivered && actualLoose == expectedLoose,
                "Unrelated malformed stack changed the selected quantity or overflow result: "
                    + expectedDelivered + " / " + actualDelivered + " ; " + expectedLoose + " / " + actualLoose);
            Require(query.CountFacilityBufferQuantity("qa:missing", "") == 0
                && query.CountLooseOrStoredQuantityExcludingDestination("qa:missing", "") == 0,
                "Absent item quantity must not inspect unrelated mass.");
            comparisons += 4;
            if (bad == null) return;
            repository.Records.Clear(); repository.Records.Add(bad);
            foreach (bool delivered in new[] { false, true })
            {
                bad.state = delivered ? WorldItemStackState.FacilityBuffer : WorldItemStackState.Stored;
                string expected = Outcome(() => CountLegacy(legacy, bad.itemId, "", delivered));
                string actual = Outcome(() => delivered ? query.CountFacilityBufferQuantity(bad.itemId, "")
                    : query.CountLooseOrStoredQuantityExcludingDestination(bad.itemId, ""));
                Require(!expected.StartsWith("value=", StringComparison.Ordinal) && expected == actual,
                    "Selected malformed stack lost its original failure.");
                Require(!Outcome(() => query.GetAllStacks().Count).StartsWith("value=", StringComparison.Ordinal),
                    "Full snapshots stopped rejecting malformed physical state.");
                comparisons++; failures++;
            }
        }
        Fault(null); // Checked overflow; the delivered query has no match.
        Fault(Record("qa:unknown-item", 1, WorldItemStackState.Stored, "elsewhere"));
        var nullComponents = Record("material:lumber", 1, WorldItemStackState.Stored, "elsewhere");
        nullComponents.components = null; Fault(nullComponents);
        string equipment = catalog.All.First(value => PhysicalItemIds.TryGetEquipmentDefinitionId(value.ItemId, out _)).ItemId;
        Fault(Record(equipment, 1, WorldItemStackState.Stored, "elsewhere"));
        var malformed = Record(equipment, 1, WorldItemStackState.Stored, "elsewhere");
        malformed.components.Add(new() { componentTypeId = ItemInstanceComponentIds.Equipment });
        Fault(malformed);
        malformed.components.Add(new() { componentTypeId = ItemInstanceComponentIds.Apparel });
        Fault(malformed);

        repository.Records.Clear();
        repository.Records.Add(Record("material:lumber", 7, WorldItemStackState.Loose, "a"));
        var liveRows = repository.Records;
        Compare("material:lumber", "");
        RootBoundary(roots, "BeginRestoreStaging");
        var candidate = new WorldItemRepositoryState();
        candidate.Records.Add(Record("material:lumber", 13, WorldItemStackState.Loose, "a"));
        roots.Replace(candidate); Compare("material:lumber", "");
        Require(query.CountLooseOrStoredQuantityExcludingDestination("material:lumber", "") == 13, "Stock did not follow candidate root.");
        RootBoundary(roots, "DiscardRestoreStaging"); Compare("material:lumber", "");
        Require(ReferenceEquals(repository.Records, liveRows) && query.CountLooseOrStoredQuantityExcludingDestination("material:lumber", "") == 7,
            "Stock did not return to live after discarded restore.");
        RootBoundary(roots, "BeginRestoreStaging"); roots.Replace(candidate);
        RootBoundary(roots, "PublishRestoreStaging"); Compare("material:lumber", "");
        Require(ReferenceEquals(repository.Records, candidate.Records), "Stock cached the old root.");

        // Public snapshots still own their mutable component/value copies.
        repository.Records.Clear();
        var rich = Record("material:lumber", 5, WorldItemStackState.Loose, "a");
        rich.components.Add(new() { componentTypeId = "qa:metadata", values = new() { new() { key = "name", stringValue = "original" } } });
        repository.Records.Add(rich);
        var captured = query.GetAllStacks()[0];
        captured.Components[0].values[0].stringValue = "external";
        Require(rich.components[0].values[0].stringValue == "original", "Stock snapshot leaked component ownership.");
        Compare("material:lumber", "");

        var report = new StringBuilder($"PRODUCTION_STOCK_SCALAR=PASS\ncomparisons={comparisons}; matched_failure_queries={failures}\n");
        report.AppendLine("oracle=2632fede original snapshot projection and production predicates; checked overflow; selected-stack validation before sum; unrelated faults excluded; full snapshots still reject faults; root candidate/discard/publish; detached components");
        report.AppendLine("measurement=8 alternating samples; 8 query pairs per method/sample; no GC-byte claim; validation/mass costs remain");
        foreach (int count in new[] { 0, 100, 1000 })
            foreach (bool componentRich in new[] { false, true })
            {
                repository.Records.Clear();
                for (int i = 0; i < count; ++i)
                {
                    var record = Record("material:lumber", 3, i % 2 == 0 ? WorldItemStackState.Loose : WorldItemStackState.FacilityBuffer, "a");
                    if (componentRich) record.components.Add(new() { componentTypeId = "qa:metadata", values = Enumerable.Range(0, 10)
                        .Select(j => new ItemStateValueSaveData { key = "field:" + j, stringValue = "value:" + j }).ToList() });
                    repository.Records.Add(record);
                }
                int Run(bool scalar)
                {
                    int result = 0;
                    for (int i = 0; i < 8; ++i)
                        result += scalar ? query.CountFacilityBufferQuantity("material:lumber", "a")
                                + query.CountLooseOrStoredQuantityExcludingDestination("material:lumber", "")
                            : CountLegacy(legacy, "material:lumber", "a", true) + CountLegacy(legacy, "material:lumber", "", false);
                    return result;
                }
                int checksum = Run(false); Require(Run(true) == checksum, "Stock benchmark checksum mismatch.");
                for (int sample = 0; sample < 8; ++sample)
                {
                    var times = new double[2];
                    for (int order = 0; order < 2; ++order)
                    {
                        int mode = (sample + order) % 2;
                        var watch = Stopwatch.StartNew();
                        Require(Run(mode == 1) == checksum, "Stock measured result changed.");
                        watch.Stop(); times[mode] = watch.Elapsed.TotalMilliseconds;
                    }
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "stacks={0};rich={1};sample={2};legacy_ms={3:R};scalar_ms={4:R};checksum={5}", count, componentRich, sample, times[0], times[1], checksum));
                }
            }
        return report.ToString();
    }

    private static int CountLegacy(LegacyStock stock, string item, string destination, bool delivered)
    {
        item = item?.Trim() ?? string.Empty; destination = destination?.Trim() ?? string.Empty;
        return stock.GetAllStacks().Where(value => value != null && value.Quantity > 0
            && string.Equals(value.ItemId, item, StringComparison.Ordinal)
            && (delivered
                ? value.State == WorldItemStackState.FacilityBuffer && (destination.Length == 0 || string.Equals(value.DestinationId, destination, StringComparison.Ordinal))
                : (value.State == WorldItemStackState.Loose || value.State == WorldItemStackState.Stored) && (destination.Length == 0 || !string.Equals(value.DestinationId, destination, StringComparison.Ordinal))))
            .Sum(value => value.Quantity);
    }
    private static string Outcome(Func<int> query)
    {
        try { return "value=" + query(); }
        catch (Exception exception) { return exception.GetType().FullName + ":" + exception.Message + ":" + (exception as ArgumentException)?.ParamName; }
    }
    private static void RootBoundary(DungeonRuntimeAggregateRootStore store, string method) =>
        typeof(DungeonRuntimeAggregateRootStore).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(store, null);
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    private sealed class LegacyStock
    {
        private readonly WorldItemRepository repository;
        private readonly IDungeonItemCatalogProvider catalog;
        private readonly IPhysicalItemMassQuery massQuery;
        public LegacyStock(WorldItemRepository repository, IDungeonItemCatalogProvider catalog, IPhysicalItemMassQuery mass)
        { this.repository = repository; this.catalog = catalog; massQuery = mass; }
        public IReadOnlyList<WorldItemStackSnapshot> GetAllStacks() => repository.Records
            .Where(record => record != null && record.quantity > 0).Select(CreateSnapshot).ToArray();

        private WorldItemStackSnapshot CreateSnapshot(WorldItemStackRecord record)
        {
            DungeonItemDefinition definition = catalog.GetDefinition(record.itemId);
            return new WorldItemStackSnapshot
            {
                StackId = record.stackId,
                ContentRevision = repository.ItemStackVersion,
                ReservationRevision = record.reservationRevision,
                ItemInstanceId = record.itemInstanceId,
                ItemId = record.itemId,
                DisplayName = definition.DisplayName,
                Description = definition.Description,
                StockCategory = definition.StockCategory,
                Quantity = record.quantity,
                ReservedQuantity = ResolveReservedQuantity(record),
                UnitPrice = definition.UnitPrice,
                UnitWeight = massQuery
                    .GetStackUnitMass(
                        (ItemDefinitionId)record.itemId,
                        PhysicalItemMassSubjectAdapter.Create(
                            massQuery,
                            (ItemDefinitionId)record.itemId,
                            record.itemInstanceId,
                            record.components))
                    .Value / 1000f,
                Sprite = definition.Sprite,
                State = record.state,
                Position = record.position,
                ReservedByPersistentId = record.reservedByPersistentId,
                DestinationId = record.destinationId,
                AggregationCohortId = record.aggregationCohortId,
                SourceStorageDestinationId = record.sourceStorageDestinationId,
                HasDestinationPosition = record.hasDestinationPosition,
                DestinationPosition = record.destinationPosition,
                Forbidden = record.forbidden,
                SourceCharacterId = record.sourceCharacterId,
                SourceDisplayName = record.sourceDisplayName,
                SourceSpeciesTag = record.sourceSpeciesTag,
                SourceDeathReason = record.sourceDeathReason,
                EmergencyButcheryAllowed = record.emergencyButcheryAllowed,
                WasteOrigin = record.wasteOrigin,
                Contamination = record.contamination,
                DropDisposition = record.dropDisposition,
                RecoveryOwnerOperationId = record.recoveryOwnerOperationId,
                RecoverySourceStackId = record.recoverySourceStackId,
                RecoveryCarrierPersistentId = record.recoveryCarrierPersistentId,
                RecoveryInterruptionKind = record.recoveryInterruptionKind,
                DroppedAtGameTime = record.droppedAtGameTime,
                RecoveryDeadlineGameTime = record.recoveryDeadlineGameTime,
                Components = record.components
                    .Where(component => component != null)
                    .Select(component => component.Clone())
                    .ToArray()
            };
        }

        private static int ResolveReservedQuantity(WorldItemStackRecord record) =>
            Mathf.Clamp(
                record.reservedQuantity,
                0,
                Mathf.Max(0, record.quantity));
    }
}
#endif
