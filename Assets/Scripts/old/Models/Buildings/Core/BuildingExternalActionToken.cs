using System;

public sealed class BuildingExternalActionToken
{
    public BuildingExternalActionToken(
        string ownerId,
        int generation,
        int variant,
        string actionType,
        int actionBranch,
        float serviceDurationMultiplier = 1f)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
            throw new ArgumentException("An external action owner is required.", nameof(ownerId));
        if (generation <= 0)
            throw new ArgumentOutOfRangeException(nameof(generation));
        if (variant <= 0)
            throw new ArgumentOutOfRangeException(nameof(variant));
        if (string.IsNullOrWhiteSpace(actionType))
            throw new ArgumentException("An external action type is required.", nameof(actionType));
        if (actionBranch <= 0)
            throw new ArgumentOutOfRangeException(nameof(actionBranch));
        if (float.IsNaN(serviceDurationMultiplier)
            || float.IsInfinity(serviceDurationMultiplier)
            || serviceDurationMultiplier < 1f)
            throw new ArgumentOutOfRangeException(nameof(serviceDurationMultiplier));

        OwnerId = ownerId;
        Generation = generation;
        Variant = variant;
        ActionType = actionType;
        ActionBranch = actionBranch;
        ServiceDurationMultiplier = serviceDurationMultiplier;
    }

    public string OwnerId { get; }
    public int Generation { get; }
    public int Variant { get; }
    public string ActionType { get; }
    public int ActionBranch { get; }
    public float ServiceDurationMultiplier { get; }
}
