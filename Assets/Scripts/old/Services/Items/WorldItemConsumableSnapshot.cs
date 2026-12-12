using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;

// An optional detached value read. No component arrays or cache objects leave the owner.
internal interface IWorldItemConsumableSnapshotQuery
{
    IReadOnlyList<WorldItemConsumableSnapshot> GetConsumableSnapshots();
    bool AnyConsumableSnapshot(Func<WorldItemConsumableSnapshot, bool> matches);
    bool AnyConsumableSnapshot(string itemId, Func<WorldItemConsumableSnapshot, bool> matches) =>
        AnyConsumableSnapshot(stack => string.Equals(stack.ItemId, itemId, StringComparison.Ordinal) && matches(stack));
}

internal readonly struct WorldItemConsumableSnapshot
{
    internal WorldItemConsumableSnapshot(WorldItemStackSnapshot stack)
    {
        StackId = stack.StackId;
        ItemId = stack.ItemId;
        Quantity = stack.Quantity;
        State = stack.State;
        DestinationId = stack.DestinationId;
        Forbidden = stack.Forbidden;
        ReservedQuantity = stack.ReservedQuantity;
        Contamination = stack.Contamination;
        WasteOrigin = stack.WasteOrigin;
        Position = stack.Position;
        var component = stack.Components?.FirstOrDefault(value => value != null
            && string.Equals(value.componentTypeId, ItemInstanceComponentIds.Freshness, System.StringComparison.Ordinal));
        var remaining = component?.values?.FirstOrDefault(value => value != null && value.key == "remaining-seconds");
        var preserved = component?.values?.FirstOrDefault(value => value != null && value.key == "preserved");
        RemainingSecondsOverride = remaining?.kind == ItemStateValueKind.Decimal ? (double?)remaining.decimalValue : null;
        PreservedOverride = preserved?.kind == ItemStateValueKind.Boolean ? (bool?)preserved.booleanValue : null;
    }

    internal WorldItemConsumableSnapshot(WorldItemStackRecord stack)
    {
        StackId = stack.stackId;
        ItemId = stack.itemId;
        Quantity = Mathf.Max(0, stack.quantity);
        State = stack.state;
        DestinationId = stack.destinationId ?? string.Empty;
        Forbidden = stack.forbidden;
        ReservedQuantity = Mathf.Clamp(stack.reservedQuantity, 0, Quantity);
        Contamination = Mathf.Clamp(stack.contamination, 0f, 100f);
        WasteOrigin = stack.wasteOrigin;
        Position = stack.position;
        ItemInstanceComponentSaveData freshness = null;
        if (stack.components != null)
            for (int index = 0; index < stack.components.Count; index++)
            {
                ItemInstanceComponentSaveData candidate = stack.components[index];
                if (candidate != null && string.Equals(candidate.componentTypeId?.Trim(),
                    ItemInstanceComponentIds.Freshness, System.StringComparison.Ordinal))
                {
                    freshness = candidate;
                    break;
                }
            }
        ItemStateValueSaveData remaining = FindFreshnessValue(freshness, "remaining-seconds");
        ItemStateValueSaveData preserved = FindFreshnessValue(freshness, "preserved");
        RemainingSecondsOverride = remaining?.kind == ItemStateValueKind.Decimal ? (double?)remaining.decimalValue : null;
        PreservedOverride = preserved?.kind == ItemStateValueKind.Boolean ? (bool?)preserved.booleanValue : null;
    }

    // Match the first normalized key, including a first value of the wrong kind.
    private static ItemStateValueSaveData FindFreshnessValue(ItemInstanceComponentSaveData component, string key)
    {
        if (component?.values == null) return null;
        for (int index = 0; index < component.values.Count; index++)
        {
            ItemStateValueSaveData value = component.values[index];
            if (value != null && string.Equals(value.key?.Trim(), key, System.StringComparison.Ordinal))
                return value;
        }
        return null;
    }

    internal string StackId { get; }
    internal string ItemId { get; }
    internal int Quantity { get; }
    internal WorldItemStackState State { get; }
    internal string DestinationId { get; }
    internal bool Forbidden { get; }
    internal int ReservedQuantity { get; }
    internal float Contamination { get; }
    internal WasteOriginKind WasteOrigin { get; }
    internal Vector2Int Position { get; }
    internal double? RemainingSecondsOverride { get; }
    internal bool? PreservedOverride { get; }
}
