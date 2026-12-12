using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum BuildingVisitOutcome
{
    None = 0,
    InProgress = 1,
    Completed = 2,
    Failed = 3,
    Abandoned = 4
}

public enum BuildingInteractionFailureKind
{
    None = 0,
    ActorUnavailable = 1,
    ActionReplaced = 2,
    FacilityDestroyed = 3,
    AdmissionRejected = 4,
    ServiceUnavailable = 5,
    ResourceUnavailable = 6,
    ConsumptionFailed = 7
}

public static class BuildingActivityKinds
{
    public const string FacilityUse = "activity:facility-use";
    public const string Shopping = "activity:shopping";
    public const string Social = "activity:social";
    public const string Stock = "activity:stock";
    public const string Work = "activity:work";
}

public static class BuildingActivityOutcomes
{
    public const string Progress = "outcome:progress";
    public const string Completed = "outcome:completed";
    public const string Failed = "outcome:failed";
    public const string Cancelled = "outcome:cancelled";
    public const string Responded = "outcome:responded";
    public const string Damaged = "outcome:damaged";
    public const string Blocked = "outcome:blocked";
    public const string Started = "outcome:started";
}

public readonly struct BuildingVisitorSnapshot
{
    public BuildingVisitorSnapshot(
        string persistentId,
        string displayName,
        Vector3 position,
        bool isRuntimeActive,
        bool isInternalStaff,
        bool canMove,
        float stayDurationMultiplier,
        float revenueMultiplier,
        float personalityPatience,
        float modelPatience,
        float crimeRiskMultiplier,
        float productionOutputMultiplier,
        int stockProductionBonus,
        float expeditionStress,
        float mood,
        float hunger,
        float fun,
        float sleep,
        float excretion,
        float hygiene,
        float currentHealth = 0f,
        float maximumHealth = 0f,
        float injurySeverity = 0f,
        IReadOnlyList<string> activeConditionIds = null)
    {
        PersistentId = persistentId ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        Position = position;
        IsRuntimeActive = isRuntimeActive;
        IsInternalStaff = isInternalStaff;
        CanMove = canMove;
        StayDurationMultiplier = stayDurationMultiplier;
        RevenueMultiplier = revenueMultiplier;
        PersonalityPatience = personalityPatience;
        ModelPatience = modelPatience;
        CrimeRiskMultiplier = crimeRiskMultiplier;
        ProductionOutputMultiplier = productionOutputMultiplier;
        StockProductionBonus = stockProductionBonus;
        ExpeditionStress = expeditionStress;
        Mood = mood;
        Hunger = hunger;
        Fun = fun;
        Sleep = sleep;
        Excretion = excretion;
        Hygiene = hygiene;
        CurrentHealth = Mathf.Max(0f, currentHealth);
        MaximumHealth = Mathf.Max(0f, maximumHealth);
        InjurySeverity = Mathf.Max(0f, injurySeverity);
        ActiveConditionIds = activeConditionIds ?? System.Array.Empty<string>();
    }

    public string PersistentId { get; }
    public string DisplayName { get; }
    public Vector3 Position { get; }
    public bool IsRuntimeActive { get; }
    public bool IsInternalStaff { get; }
    public bool CanMove { get; }
    public float StayDurationMultiplier { get; }
    public float RevenueMultiplier { get; }
    public float PersonalityPatience { get; }
    public float ModelPatience { get; }
    public float CrimeRiskMultiplier { get; }
    public float ProductionOutputMultiplier { get; }
    public int StockProductionBonus { get; }
    public float ExpeditionStress { get; }
    public float Mood { get; }
    public float Hunger { get; }
    public float Fun { get; }
    public float Sleep { get; }
    public float Excretion { get; }
    public float Hygiene { get; }
    public float CurrentHealth { get; }
    public float MaximumHealth { get; }
    public float InjurySeverity { get; }
    public IReadOnlyList<string> ActiveConditionIds { get; }
}

public readonly struct BuildingActivitySnapshot
{
    public BuildingActivitySnapshot(
        string kindId,
        string outcomeId,
        string factText,
        string actionId = "",
        string reasonCode = "",
        float value = 0f,
        int quantity = 0,
        float sentiment = 0f,
        bool bubbleEligible = false,
        int absoluteDay = 0)
    {
        KindId = kindId ?? string.Empty;
        OutcomeId = outcomeId ?? string.Empty;
        FactText = factText ?? string.Empty;
        ActionId = actionId ?? string.Empty;
        ReasonCode = reasonCode ?? string.Empty;
        Value = value;
        Quantity = quantity;
        Sentiment = sentiment;
        BubbleEligible = bubbleEligible;
        if (absoluteDay < 0) throw new ArgumentOutOfRangeException(nameof(absoluteDay));
        AbsoluteDay = absoluteDay;
        WorkTypeId = string.Empty;
    }

    public BuildingActivitySnapshot(
        string kindId,
        string outcomeId,
        string factText,
        string workTypeId,
        string actionId,
        string reasonCode,
        float value,
        int quantity,
        bool bubbleEligible,
        int absoluteDay = 0)
        : this(
            kindId,
            outcomeId,
            factText,
            actionId,
            reasonCode,
            value,
            quantity,
            0f,
            bubbleEligible,
            absoluteDay)
    {
        WorkTypeId = workTypeId ?? string.Empty;
    }

    public string KindId { get; }
    public string OutcomeId { get; }
    public string FactText { get; }
    public string ActionId { get; }
    public string ReasonCode { get; }
    public float Value { get; }
    public int Quantity { get; }
    public float Sentiment { get; }
    public bool BubbleEligible { get; }
    public string WorkTypeId { get; }
    public int AbsoluteDay { get; }
}

public readonly struct BuildingRetailOfferSnapshot
{
    public BuildingRetailOfferSnapshot(int itemId, int cost)
    {
        ItemId = itemId;
        Cost = cost;
    }

    public int ItemId { get; }
    public int Cost { get; }
}

public readonly struct BuildingNeedRecoverySnapshot
{
    public BuildingNeedRecoverySnapshot(
        float sleep,
        float mood,
        float fun,
        float hunger,
        float excretion,
        float hygiene,
        string sourceId,
        IReadOnlyList<string> activeConditionIds,
        string sourceName)
        : this(
            sleep,
            mood,
            fun,
            hunger,
            excretion,
            hygiene,
            sourceId,
            sourceName,
            activeConditionIds)
    {
    }

    public BuildingNeedRecoverySnapshot(
        float sleep,
        float mood,
        float fun,
        float hunger,
        float excretion,
        float hygiene,
        string sourceId,
        string sourceName,
        IReadOnlyList<string> activeConditionIds = null)
    {
        Sleep = sleep;
        Mood = mood;
        Fun = fun;
        Hunger = hunger;
        Excretion = excretion;
        Hygiene = hygiene;
        SourceId = sourceId ?? string.Empty;
        SourceName = sourceName ?? string.Empty;
        ActiveConditionIds = activeConditionIds ?? System.Array.Empty<string>();
    }

    public float Sleep { get; }
    public float Mood { get; }
    public float Fun { get; }
    public float Hunger { get; }
    public float Excretion { get; }
    public float Hygiene { get; }
    public string SourceId { get; }
    public string SourceName { get; }
    public IReadOnlyList<string> ActiveConditionIds { get; }
}

public readonly struct BuildingMealUseSnapshot
{
    public BuildingMealUseSnapshot(
        bool success,
        string failureCode,
        string displayName,
        int unitPrice,
        bool acceptedPending = false,
        string operationId = "",
        string failureDetail = "",
        bool isNoLongerNeeded = false,
        bool isRetryableUnavailable = false,
        string outcomeResultKey = "")
    {
        Success = success;
        FailureCode = failureCode ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        UnitPrice = unitPrice;
        AcceptedPending = acceptedPending;
        OperationId = operationId ?? string.Empty;
        FailureDetail = failureDetail ?? string.Empty;
        IsNoLongerNeeded = isNoLongerNeeded;
        IsRetryableUnavailable = isRetryableUnavailable;
        OutcomeResultKey = outcomeResultKey?.Trim() ?? string.Empty;
    }

    public bool Success { get; }
    public string FailureCode { get; }
    public string DisplayName { get; }
    public int UnitPrice { get; }
    public bool AcceptedPending { get; }
    public string OperationId { get; }
    public string FailureDetail { get; }

    // The consumables domain owns this classification.  Buildings deliberately
    // receive the semantic result instead of parsing another assembly's failure
    // enum or parameter vocabulary.
    public bool IsNoLongerNeeded { get; }

    // The meal candidate was valid when selected, but another actor or a
    // bounded delivery search consumed the currently available quantity before
    // this interaction committed. This is a normal retry boundary, not an AI
    // execution failure and not an accepted meal operation.
    public bool IsRetryableUnavailable { get; }
    public string OutcomeResultKey { get; }
}

public readonly struct BuildingNeedRecoveryResult
{
    public BuildingNeedRecoveryResult(IReadOnlyList<string> childResultKeys)
    {
        ChildResultKeys = childResultKeys ?? System.Array.Empty<string>();
    }

    public IReadOnlyList<string> ChildResultKeys { get; }
}

public readonly struct BuildingRoomExperienceResult
{
    public BuildingRoomExperienceResult(
        bool applied,
        IReadOnlyList<string> childResultKeys)
    {
        Applied = applied;
        ChildResultKeys = childResultKeys ?? System.Array.Empty<string>();
    }

    public bool Applied { get; }
    public IReadOnlyList<string> ChildResultKeys { get; }
}

public readonly struct BuildingRecreationalSubstanceUseSnapshot
{
    public BuildingRecreationalSubstanceUseSnapshot(
        bool success,
        string failureCode,
        string displayName,
        bool becameAddicted,
        bool overdosed,
        string outcomeResultKey = "")
    {
        Success = success;
        FailureCode = failureCode ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        BecameAddicted = becameAddicted;
        Overdosed = overdosed;
        OutcomeResultKey = outcomeResultKey?.Trim() ?? string.Empty;
    }

    public bool Success { get; }
    public string FailureCode { get; }
    public string DisplayName { get; }
    public bool BecameAddicted { get; }
    public bool Overdosed { get; }
    public string OutcomeResultKey { get; }
}

public interface IBuildingShoppingVisitorPort
{
    BuildingVisitOutcome LastVisitOutcome { get; }
    int GetShoppingCount();
    int SelectOffer(IReadOnlyList<BuildingRetailOfferSnapshot> offers);
    bool CanPay(int amount);
    IEnumerator Purchase(
        object stockToken,
        int cost,
        object expectedAction,
        IBuildingWorldEntryPort expectedFacility,
        BuildingRetailPurchaseCommitResult commitResult);
    IEnumerator PayForService(
        int amount,
        object expectedAction,
        IBuildingWorldEntryPort expectedFacility);
    void SetVisitOutcome(
        IBuildingWorldEntryPort building,
        BuildingVisitOutcome outcome);
}

public readonly struct RetailRevenueModifierSnapshot
{
    public static RetailRevenueModifierSnapshot Unmodified => new(
        string.Empty,
        1f,
        "none");

    public RetailRevenueModifierSnapshot(
        string workerId,
        float priceMultiplier,
        string skillModifierProvenance)
    {
        if (!float.IsFinite(priceMultiplier) || priceMultiplier < 1f)
            throw new ArgumentOutOfRangeException(nameof(priceMultiplier));
        WorkerId = workerId?.Trim() ?? string.Empty;
        PriceMultiplier = priceMultiplier;
        SkillModifierProvenance = string.IsNullOrWhiteSpace(
            skillModifierProvenance)
                ? "none"
                : skillModifierProvenance.Trim();
    }

    public string WorkerId { get; }
    public float PriceMultiplier { get; }
    public string SkillModifierProvenance { get; }
    public bool IsValid => float.IsFinite(PriceMultiplier)
        && PriceMultiplier >= 1f
        && SkillModifierProvenance != null;
}

public sealed class BuildingRetailPurchaseCommitResult
{
    private RetailRevenueModifierSnapshot pricingContext =
        RetailRevenueModifierSnapshot.Unmodified;

    public bool IsResolved { get; private set; }
    public bool Committed { get; private set; }
    public string FailureCode { get; private set; } = string.Empty;
    public RetailStockLotSnapshot CommittedLot { get; private set; }
    public RetailRevenueModifierSnapshot PricingContext => pricingContext;
    public string ShopUseOperationId { get; private set; } = string.Empty;
    public int ShopUseCartIndex { get; private set; } = -1;

    public void BindShopUse(string operationId, int cartIndex)
    {
        if (IsResolved || !string.IsNullOrEmpty(ShopUseOperationId)
            || string.IsNullOrWhiteSpace(operationId) || cartIndex < 0)
            throw new InvalidOperationException("Invalid retail execution binding.");
        ShopUseOperationId = operationId;
        ShopUseCartIndex = cartIndex;
    }

    public void BindPricingContext(
        in RetailRevenueModifierSnapshot context)
    {
        if (IsResolved)
            throw new InvalidOperationException(
                "Retail pricing context cannot change after resolution.");
        if (!context.IsValid)
            throw new ArgumentException(
                "Retail pricing context is invalid.",
                nameof(context));
        pricingContext = context;
    }

    public void Commit(RetailStockLotSnapshot committedLot)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException(
                $"{nameof(BuildingRetailPurchaseCommitResult)} was resolved more than once.");
        }

        if (committedLot == null
            || committedLot.quantity != 1
            || string.IsNullOrWhiteSpace(committedLot.itemDefinitionId)
            || committedLot.unitMassGrams <= 0L)
        {
            throw new ArgumentException(
                "A purchase commit requires one exact physical retail lot.",
                nameof(committedLot));
        }

        IsResolved = true;
        Committed = true;
        FailureCode = string.Empty;
        CommittedLot = committedLot.Clone();
    }

    public void Reject(string failureCode)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException(
                $"{nameof(BuildingRetailPurchaseCommitResult)} was resolved more than once.");
        }

        IsResolved = true;
        Committed = false;
        CommittedLot = null;
        FailureCode = string.IsNullOrWhiteSpace(failureCode)
            ? "purchase-commit-rejected"
            : failureCode.Trim();
    }
}

public interface IBuildingWorkforceReplanPort
{
    void RequestIdleWorkersToReplan(bool clearFailures = true);
}

public interface IBuildingVisitorPort : IBuildingCharacterPort
{
    bool IsRuntimeActive { get; }
    bool CanMove { get; }
    Vector3 Position { get; }
    BuildingVisitorSnapshot VisitorSnapshot { get; }
    IBuildingShoppingVisitorPort Shopping { get; }
    object CurrentActionToken { get; }
    bool IsCurrentAction(object expectedAction);
    bool IsCurrentActionEnded { get; }
    void SetActionPhase(
        string phase,
        IBuildingWorldEntryPort destination,
        string detail = null);
    void NotifyFacilityQueueHeartbeat(int queuePosition);
    void NotifyFacilityServiceHeartbeat();
    void ReportInteractionFailure(
        BuildingInteractionFailureKind failureKind,
        string detail,
        IBuildingWorldEntryPort destination);
    void ReportInteractionCancellation(
        BuildingInteractionFailureKind failureKind,
        string detail,
        IBuildingWorldEntryPort destination);
    IEnumerator MoveTo(Vector3 position, float speed, object expectedAction);
    IEnumerator MoveToWithResult(
        Vector3 position, float speed, object expectedAction, Action<string> completed);
    void BeginWorkerPose(object allocation);
    void EndWorkerPose(object allocation, Vector3? restoredPosition);
    IEnumerator MoveToGrid(Vector2Int position);
    void SetWorldPosition(Vector3 position);
    void HideForTraversal(float failSafeDelay);
    void RestoreTraversalVisibility();
    void ChangeLayer(string layerName);
    void FaceRight();
    void ApplyMoodFactor(
        string sourceId,
        string description,
        float amount,
        float duration,
        int stackLimit);
    void RecordActivity(
        IBuildingWorldEntryPort facility,
        BuildingActivitySnapshot activity);
    void RememberFacilityExperience(
        IBuildingWorldEntryPort facility,
        float sentiment,
        string detail);
    void ApplyNeedRecovery(BuildingNeedRecoverySnapshot recovery);
    BuildingNeedRecoveryResult ApplyNeedRecoveryDetailed(
        BuildingNeedRecoverySnapshot recovery)
    {
        ApplyNeedRecovery(recovery);
        return new BuildingNeedRecoveryResult(System.Array.Empty<string>());
    }
    bool TryConsumeMeal(
        object mealRuntime,
        IBuildingWorldEntryPort facility,
        out BuildingMealUseSnapshot result);
    bool TryGetMealConsumptionResult(
        object mealRuntime,
        string operationId,
        out BuildingMealUseSnapshot result);
    bool TryConsumeRecreationalSubstance(
        IBuildingWorldEntryPort facility,
        out BuildingRecreationalSubstanceUseSnapshot result);
    void ApplyRoomExperience(
        object roomExperienceRuntime,
        IBuildingWorldEntryPort facility,
        string activityId);
    BuildingRoomExperienceResult ApplyRoomExperienceDetailed(
        object roomExperienceRuntime,
        IBuildingWorldEntryPort facility,
        string activityId)
    {
        ApplyRoomExperience(roomExperienceRuntime, facility, activityId);
        return new BuildingRoomExperienceResult(
            false,
            System.Array.Empty<string>());
    }
    void ApplyFacilityUseCompleted(IBuildingWorldEntryPort facility);
    void ApplyExpeditionRecovery(
        float healthHealRatio,
        float injuryReduction,
        float stressRecovery);
    void AddExperience(int amount);
    void ApplyNeedDelta(string needId, float amount);
    void AddCarriedItem(string sourceId, string itemDefinitionId, int quantity);
}

public interface IBuildingCharacterDisplayQuery
{
    bool TryGetDisplayName(string persistentId, out string displayName);
}
