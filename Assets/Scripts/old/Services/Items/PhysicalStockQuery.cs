using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using DungeonStory.Balance;

public interface IStockQuery : IWarehousePhysicalStockQueryPort
{
    System.Collections.Generic.IReadOnlyList<WorldItemStackSnapshot> GetAllStacks();
    /// <summary>Positive FacilityBuffer Quantity sum; trimmed empty destination is a wildcard.
    /// Validates selected positive stacks before summing. Sum overflow is an error.</summary>
    int CountFacilityBufferQuantity(string itemId, string destinationId);
    /// <summary>Positive Loose/Stored Quantity sum, including reserved/forbidden units.
    /// Trims query inputs; empty exclusion excludes nothing. Validates selected positive stacks.</summary>
    int CountLooseOrStoredQuantityExcludingDestination(string itemId, string excludedDestinationId);
    int GetGlobalQuantity(string itemDefinitionId);
    int GetWarehouseQuantity(
        BuildingInstanceId warehouseId,
        string itemDefinitionId);
}

internal interface IWarehouseCategoryQuantityBatchQuery
{
    int GetWarehouseQuantity(IEnumerable<BuildingInstanceId> warehouseIds, StockCategory category);
}

/// <summary>
/// Rebuildable read index over authoritative physical item stacks. It owns no stock and
/// deliberately has no save DTO.
/// </summary>
public sealed class PhysicalStockQuery :
    IStockQuery,
    IWarehouseCategoryQuantityBatchQuery,
    IWarehousePhysicalMassQueryPort
{
    private static readonly Unity.Profiling.ProfilerMarker DefinitionMassMarker = new("Warehouse.Stock.DefinitionMass");
    private static readonly Unity.Profiling.ProfilerMarker RebuildMassMarker = new("Warehouse.Stock.RebuildMass");
    private static readonly Unity.Profiling.ProfilerMarker CategoryQuantityMarker = new("Warehouse.Stock.CategoryQuantity");
    private readonly WorldItemRepository repository;
    private readonly IDungeonItemCatalogProvider catalog;
    private readonly IPhysicalItemMassQuery massQuery;
    private readonly Dictionary<string, long> warehouseMassById =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> warehouseMassRevisionById =
        new(StringComparer.Ordinal);
    private int cachedMassItemStackVersion = int.MinValue;
    private long cachedMassAuthorityRevision = long.MinValue;

    public PhysicalStockQuery(
        WorldItemRepository repository,
        IDungeonItemCatalogProvider catalog,
        IPhysicalItemMassQuery massQuery)
    {
        this.repository = repository
            ?? throw new ArgumentNullException(nameof(repository));
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.massQuery = massQuery ?? throw new ArgumentNullException(nameof(massQuery));
    }

    public System.Collections.Generic.IReadOnlyList<WorldItemStackSnapshot>
        GetAllStacks() => repository.Records
            .Where(record => record != null && record.quantity > 0)
            .Select(CreateSnapshot)
            .ToArray();

    public int PhysicalItemStackVersion => repository.ItemStackVersion;
    public long PhysicalMassAuthorityRevision => massQuery.AuthorityRevision;

    public int CountFacilityBufferQuantity(string itemId, string destinationId) =>
        CountProductionQuantity(itemId, destinationId, delivered: true);

    public int CountLooseOrStoredQuantityExcludingDestination(string itemId, string excludedDestinationId) =>
        CountProductionQuantity(itemId, excludedDestinationId, delivered: false);

    private int CountProductionQuantity(string itemId, string destinationId, bool delivered)
    {
        string item = itemId?.Trim() ?? string.Empty;
        string destination = destinationId?.Trim() ?? string.Empty;
        // A quantity query validates its selected physical inputs. Unrelated
        // stacks remain the responsibility of full snapshots and save validation.
        foreach (WorldItemStackRecord record in repository.Records)
            if (MatchesProductionQuantity(record, item, destination, delivered))
                ValidateSnapshotInputs(record);

        int total = 0;
        foreach (WorldItemStackRecord record in repository.Records)
            if (MatchesProductionQuantity(record, item, destination, delivered))
                total = checked(total + record.quantity);
        return total;
    }

    private static bool MatchesProductionQuantity(
        WorldItemStackRecord record, string item, string destination, bool delivered) =>
        record != null && record.quantity > 0
        && string.Equals(record.itemId, item, StringComparison.Ordinal)
        && (delivered
            ? record.state == WorldItemStackState.FacilityBuffer
                && (destination.Length == 0 || string.Equals(record.destinationId, destination, StringComparison.Ordinal))
            : (record.state == WorldItemStackState.Loose || record.state == WorldItemStackState.Stored)
                && (destination.Length == 0 || !string.Equals(record.destinationId, destination, StringComparison.Ordinal)));

    public int GetGlobalQuantity(string itemDefinitionId)
    {
        string itemId = RequireItemId(itemDefinitionId);
        return SaturatingSum(repository.Records
            .Where(record => record != null
                && record.quantity > 0
                && string.Equals(record.itemId, itemId, StringComparison.Ordinal))
            .Select(record => record.quantity));
    }

    public int GetWarehouseQuantity(
        BuildingInstanceId warehouseId,
        string itemDefinitionId)
    {
        string itemId = RequireItemId(itemDefinitionId);
        string destinationId = RequireWarehouseDestinationId(warehouseId);
        return SaturatingSum(GetWarehouseRecords(destinationId)
            .Where(record => string.Equals(
                record.itemId,
                itemId,
                StringComparison.Ordinal))
            .Select(record => record.quantity));
    }

    public int GetWarehouseQuantity(
        BuildingInstanceId warehouseId,
        StockCategory category)
    {
        using var observation = CategoryQuantityMarker.Auto();
        string destinationId = RequireWarehouseDestinationId(warehouseId);
        long total = 0;
        foreach (WorldItemStackRecord record in repository.Records)
        {
            if (!IsWarehouseRecord(record, destinationId)) continue;
            if (catalog.GetStockCategory(record.itemId) != category) continue;
            total += record.quantity;
            if (total >= int.MaxValue) return int.MaxValue;
        }
        return (int)total;
    }

    public int GetWarehouseTotal(BuildingInstanceId warehouseId)
    {
        string destinationId = RequireWarehouseDestinationId(warehouseId);
        return SaturatingSum(GetWarehouseRecords(destinationId)
            .Select(record => record.quantity));
    }

    public int GetWarehouseQuantity(IEnumerable<BuildingInstanceId> warehouseIds, StockCategory category)
    {
        if (warehouseIds == null) throw new ArgumentNullException(nameof(warehouseIds));
        using var observation = CategoryQuantityMarker.Auto();
        using var ids = warehouseIds.GetEnumerator();
        if (!ids.MoveNext()) return 0;

        // This grouping lives only for this synchronous read. Later reads rebuild
        // it from the current records, including moves and uncommitted edits.
        var storedByDestination = new Dictionary<string, List<WorldItemStackRecord>>(StringComparer.Ordinal);
        foreach (WorldItemStackRecord record in repository.Records)
        {
            if (record == null || record.quantity <= 0 || record.state != WorldItemStackState.Stored) continue;
            string destination = string.IsNullOrWhiteSpace(record.sourceStorageDestinationId)
                ? record.destinationId : record.sourceStorageDestinationId;
            if (string.IsNullOrEmpty(destination)) continue;
            if (!storedByDestination.TryGetValue(destination, out var records))
            {
                records = new List<WorldItemStackRecord>();
                storedByDestination.Add(destination, records);
            }
            records.Add(record);
        }

        long total = 0;
        do
        {
            string destination = RequireWarehouseDestinationId(ids.Current);
            if (!storedByDestination.TryGetValue(destination, out var records)) continue;
            long warehouseTotal = 0;
            foreach (WorldItemStackRecord record in records)
            {
                if (catalog.GetStockCategory(record.itemId) != category) continue;
                warehouseTotal += record.quantity;
                if (warehouseTotal >= int.MaxValue) { warehouseTotal = int.MaxValue; break; }
            }
            // Preserve each warehouse's saturation and subsequent validation,
            // including repeated warehouse IDs supplied by the caller.
            total = Math.Min(int.MaxValue, total + warehouseTotal);
        } while (ids.MoveNext());
        return (int)total;
    }

    public long GetWarehouseStoredMassGrams(BuildingInstanceId warehouseId)
    {
        if (!warehouseId.IsValid)
        {
            throw new ArgumentException(
                "A valid warehouse BuildingInstanceId is required.",
                nameof(warehouseId));
        }
        RebuildWarehouseMassIndexIfStale();
        return warehouseMassById.TryGetValue(warehouseId.Value, out long mass)
            ? mass
            : 0L;
    }

    public long GetWarehouseStoredMassRevision(BuildingInstanceId warehouseId)
    {
        if (!warehouseId.IsValid)
        {
            throw new ArgumentException(
                "A valid warehouse BuildingInstanceId is required.",
                nameof(warehouseId));
        }

        RebuildWarehouseMassIndexIfStale();
        return warehouseMassRevisionById.TryGetValue(
            warehouseId.Value,
            out long revision)
                ? revision
                : 0L;
    }

    public long GetDefinitionUnitMassGrams(string itemDefinitionId)
    {
        using var observation = DefinitionMassMarker.Auto();
        string itemId = itemDefinitionId?.Trim() ?? string.Empty;
        if (itemId.Length == 0)
            throw new KeyNotFoundException($"Unknown physical item definition '{itemId}'.");
        // The mass authority already validates canonical definition membership.
        // Do not create a display/catalog DTO just to repeat that membership check.
        return massQuery.GetDefinitionUnitMass((ItemDefinitionId)itemId).Value;
    }

    private System.Collections.Generic.IEnumerable<WorldItemStackRecord>
        GetWarehouseRecords(string destinationId)
    {
        return repository.Records.Where(record => IsWarehouseRecord(record, destinationId));
    }

    private static bool IsWarehouseRecord(WorldItemStackRecord record, string destinationId) =>
        record != null
            && record.quantity > 0
            && record.state == WorldItemStackState.Stored
            && string.Equals(
                string.IsNullOrWhiteSpace(record.sourceStorageDestinationId)
                    ? record.destinationId
                    : record.sourceStorageDestinationId,
                destinationId,
                StringComparison.Ordinal);

    private void RebuildWarehouseMassIndexIfStale()
    {
        int itemStackVersion = repository.ItemStackVersion;
        long massAuthorityRevision = massQuery.AuthorityRevision;
        if (cachedMassItemStackVersion == itemStackVersion
            && cachedMassAuthorityRevision == massAuthorityRevision)
        {
            return;
        }

        using var observation = RebuildMassMarker.Auto();
        Dictionary<string, long> rebuiltMassById = new(StringComparer.Ordinal);
        foreach (WorldItemStackRecord record in repository.Records)
        {
            if (record == null
                || record.quantity <= 0
                || record.state != WorldItemStackState.Stored)
            {
                continue;
            }

            string destinationId = string.IsNullOrWhiteSpace(
                    record.sourceStorageDestinationId)
                ? record.destinationId
                : record.sourceStorageDestinationId;
            if (string.IsNullOrWhiteSpace(destinationId)
                || !destinationId.StartsWith(
                    WorldItemStackRuntime.WarehouseStorageDestinationPrefix,
                    StringComparison.Ordinal))
            {
                continue;
            }

            PhysicalItemMassSubject subject =
                PhysicalItemMassSubjectAdapter.Create(
                    massQuery,
                    (ItemDefinitionId)record.itemId,
                    record.itemInstanceId,
                    record.components);
            long stackMass = massQuery
                .GetStackUnitMass((ItemDefinitionId)record.itemId, subject)
                .Multiply(record.quantity)
                .Value;
            string warehouseId = destinationId.Substring(
                WorldItemStackRuntime.WarehouseStorageDestinationPrefix.Length);
            if (warehouseId.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Warehouse Stored destination '{destinationId}' has no owner ID.");
            }
            rebuiltMassById.TryGetValue(warehouseId, out long existing);
            rebuiltMassById[warehouseId] = checked(existing + stackMass);
        }

        HashSet<string> changedWarehouseIds = new(
            warehouseMassById.Keys,
            StringComparer.Ordinal);
        changedWarehouseIds.UnionWith(rebuiltMassById.Keys);
        foreach (string warehouseId in changedWarehouseIds)
        {
            warehouseMassById.TryGetValue(warehouseId, out long before);
            rebuiltMassById.TryGetValue(warehouseId, out long after);
            if (before == after)
            {
                continue;
            }

            warehouseMassRevisionById.TryGetValue(
                warehouseId,
                out long currentRevision);
            warehouseMassRevisionById[warehouseId] =
                checked(currentRevision + 1L);
        }

        warehouseMassById.Clear();
        foreach (KeyValuePair<string, long> pair in rebuiltMassById)
        {
            warehouseMassById.Add(pair.Key, pair.Value);
        }

        cachedMassItemStackVersion = itemStackVersion;
        cachedMassAuthorityRevision = massAuthorityRevision;
    }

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
            UnitWeight = GetValidatedUnitWeight(record),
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

    private void ValidateSnapshotInputs(WorldItemStackRecord record)
    {
        DungeonItemDefinition definition = catalog.GetDefinition(record.itemId);
        // The original projection reads the definition before asking for mass.
        _ = definition.DisplayName;
        GetValidatedUnitWeight(record);
    }

    private float GetValidatedUnitWeight(WorldItemStackRecord record)
    {
        float unitWeight = massQuery.GetStackUnitMass(
            (ItemDefinitionId)record.itemId,
            PhysicalItemMassSubjectAdapter.Create(massQuery, (ItemDefinitionId)record.itemId,
                record.itemInstanceId, record.components)).Value / 1000f;
        if (record.components == null)
            throw new ArgumentNullException("source");
        return unitWeight;
    }

    private static int ResolveReservedQuantity(WorldItemStackRecord record) =>
        Mathf.Clamp(
            record.reservedQuantity,
            0,
            Mathf.Max(0, record.quantity));

    private string RequireItemId(string itemDefinitionId)
    {
        string itemId = itemDefinitionId?.Trim() ?? string.Empty;
        if (!catalog.TryGetDefinition(itemId, out _))
        {
            throw new System.Collections.Generic.KeyNotFoundException(
                $"Unknown physical item definition '{itemId}'.");
        }

        return itemId;
    }

    private static string RequireWarehouseDestinationId(
        BuildingInstanceId warehouseId)
    {
        if (!warehouseId.IsValid)
        {
            throw new ArgumentException(
                "A valid warehouse BuildingInstanceId is required.",
                nameof(warehouseId));
        }

        return WorldItemStackRuntime.WarehouseStorageDestinationPrefix
            + warehouseId.Value;
    }

    private static int SaturatingSum(System.Collections.Generic.IEnumerable<int> values)
    {
        long total = 0L;
        foreach (int value in values)
        {
            total += Math.Max(0, value);
            if (total >= int.MaxValue)
            {
                return int.MaxValue;
            }
        }

        return (int)total;
    }
}

/// <summary>
/// Derived diagnostic observer for physical loose stacks. It owns only first-seen
/// timestamps and never changes stock, destinations, walkability, or traversal cost.
/// </summary>
public sealed class FloorClutterDiagnosticsQuery : IFloorClutterDiagnosticsQuery
{
    private readonly IStockQuery stock;
    private readonly System.Collections.Generic.Dictionary<string, Observation> observations =
        new(System.StringComparer.Ordinal);

    private readonly struct Observation
    {
        internal Observation(Vector2Int position, float firstSeenAt)
        {
            Position = position;
            FirstSeenAt = firstSeenAt;
        }

        internal Vector2Int Position { get; }
        internal float FirstSeenAt { get; }
    }

    public FloorClutterDiagnosticsQuery(IStockQuery stock)
    {
        this.stock = stock ?? throw new ArgumentNullException(nameof(stock));
    }

    public FloorClutterAssessment Capture(
        Grid grid,
        DungeonSpaceLayoutSnapshot layout,
        float currentGameTime)
    {
        if (grid == null)
            throw new ArgumentNullException(nameof(grid));
        if (layout == null)
            throw new ArgumentNullException(nameof(layout));
        if (currentGameTime < 0f || float.IsNaN(currentGameTime)
            || float.IsInfinity(currentGameTime))
            throw new ArgumentOutOfRangeException(nameof(currentGameTime));

        float graceSeconds = Mathf.Min(
            layout.GameDaySeconds * 0.25f,
            Mathf.Max(
                15f,
                layout.CleanRunP95HaulDispatchAndDeliverySeconds * 2f));
        System.Collections.Generic.HashSet<string> liveCandidates =
            new(System.StringComparer.Ordinal);
        System.Collections.Generic.List<FloorClutterStackAssessment> outside = new();
        int looseStacks = 0;
        int looseQuantity = 0;
        foreach (WorldItemStackSnapshot stack in stock.GetAllStacks())
        {
            if (stack == null
                || stack.State != WorldItemStackState.Loose
                || stack.Quantity <= 0
                || !string.IsNullOrEmpty(stack.DestinationId))
                continue;
            looseStacks++;
            looseQuantity = checked(looseQuantity + stack.Quantity);
            SpatialCellRole roles = layout.GetRoles(stack.Position);
            if ((roles & (SpatialCellRole.StorageBuffer
                    | SpatialCellRole.OverflowContainment
                    | SpatialCellRole.AuthorizedLooseSource)) != 0)
                continue;

            liveCandidates.Add(stack.StackId);
            if (!observations.TryGetValue(stack.StackId, out Observation observation)
                || observation.Position != stack.Position
                || currentGameTime < observation.FirstSeenAt)
            {
                observation = new Observation(stack.Position, currentGameTime);
                observations[stack.StackId] = observation;
            }
            bool transientRecovery = stack.IsTransientCarryRecoveryDrop;
            float firstSeenAt = transientRecovery
                ? (float)stack.DroppedAtGameTime
                : observation.FirstSeenAt;
            float deadline = transientRecovery
                ? (float)stack.RecoveryDeadlineGameTime
                : firstSeenAt + graceSeconds;
            float age = Mathf.Max(0f, currentGameTime - firstSeenAt);
            bool criticalCell = (roles & SpatialCellRole.EmergencyEgress) != 0
                || layout.IsCriticalAccess(stack.Position);
            bool recoveryExpired = currentGameTime > deadline;
            bool immediate = criticalCell
                && (!transientRecovery || recoveryExpired);
            outside.Add(new FloorClutterStackAssessment(
                stack.StackId,
                stack.Position,
                stack.Quantity,
                age,
                roles,
                immediate,
                immediate || recoveryExpired,
                stack.DropDisposition,
                stack.RecoveryOwnerOperationId,
                stack.RecoveryCarrierPersistentId,
                stack.RecoveryInterruptionKind,
                deadline));
        }

        foreach (string stale in observations.Keys
                     .Where(value => !liveCandidates.Contains(value))
                     .ToArray())
            observations.Remove(stale);
        outside.Sort((left, right) =>
            string.CompareOrdinal(left.StackId, right.StackId));
        return new FloorClutterAssessment(
            graceSeconds,
            looseStacks,
            looseQuantity,
            outside);
    }
}
