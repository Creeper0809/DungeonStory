using System.Collections.Generic;
using System;
using Unity.Profiling;
using UnityEngine;

internal interface IWorldItemDeliveryAssignmentQuery
{
    WorldItemDeliveryAssignmentRead GetDeliveryAssignments();
}

// Immutable values derived from one fully validated private world snapshot cache.
// Keys retain strings only; no stack, component or repository references escape.
internal sealed class WorldItemDeliveryAssignmentRead
{
    private static readonly ProfilerMarker BuildMarker = new("WorldItems.DeliveryAssignments.Build");
    private static readonly ProfilerMarker LookupMarker = new("WorldItems.DeliveryAssignments.Lookup");
    private const byte Reserved = 1;
    private const byte Archived = 2;
    private readonly Dictionary<(string ItemId, string DestinationId), byte> assignments = new();
    private readonly Dictionary<ValueTuple<string>, Vector2Int> firstPositions = new();

    internal WorldItemDeliveryAssignmentRead(IReadOnlyList<WorldItemStackSnapshot> snapshots)
    {
        using var observation = BuildMarker.Auto();
        foreach (WorldItemStackSnapshot stack in snapshots)
        {
            if (stack == null || stack.Quantity <= 0)
                continue;
            var key = (stack.ItemId, stack.DestinationId);
            assignments.TryGetValue(key, out byte flags);
            if (stack.HasReservations) flags |= Reserved;
            if (stack.State == WorldItemStackState.FacilityBuffer) flags |= Archived;
            assignments[key] = flags;
            var item = ValueTuple.Create(stack.ItemId);
            if (!firstPositions.ContainsKey(item)) firstPositions.Add(item, stack.Position);
        }
    }

    internal bool HasStacks => assignments.Count > 0;

    internal bool TryGetAssignment(string itemId, string destinationId, out bool hasReservations)
    {
        using var observation = LookupMarker.Auto();
        bool found = assignments.TryGetValue((itemId, destinationId), out byte flags);
        hasReservations = (flags & Reserved) != 0;
        return found;
    }

    internal bool HasArchivedStack(string itemId, string destinationId)
    {
        using var observation = LookupMarker.Auto();
        return assignments.TryGetValue((itemId, destinationId), out byte flags)
            && (flags & Archived) != 0;
    }

    internal bool TryGetFirstPosition(string itemId, out Vector2Int position)
    {
        using var observation = LookupMarker.Auto();
        return firstPositions.TryGetValue(ValueTuple.Create(itemId), out position);
    }
}
