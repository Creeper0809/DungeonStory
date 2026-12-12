using System;
using System.Collections.Generic;
using UnityEngine;



public enum ConveyorStallReason
{
    None = 0,
    PowerUnavailable = 1,
    IntentionallyStopped = 2,
    InputPortFull = 3,
    FilterMismatch = 4,
    DestinationFull = 5,
    NextSegmentOccupied = 6,
    NoRoute = 7,
    CyclicDeadlock = 8,
    OverflowBlocked = 9
}

public enum ConveyorNetworkState
{
    Running = 0,
    Stalled = 1,
    Deadlocked = 2,
    Unpowered = 3,
    Stopped = 4
}

public static class ConveyorNetworkStateEvaluator
{
    public static ConveyorNetworkState Evaluate(
        bool cyclic,
        int payloadCount,
        int totalCapacity,
        bool networkHasNoProgress,
        bool allUnpowered,
        bool allStopped,
        float longestStallSeconds,
        float stallThresholdSeconds = 30f)
    {
        if (payloadCount > 0 && allUnpowered)
        {
            return ConveyorNetworkState.Unpowered;
        }

        if (payloadCount > 0 && allStopped)
        {
            return ConveyorNetworkState.Stopped;
        }

        if (cyclic
            && payloadCount > 0
            && totalCapacity > 0
            && payloadCount >= totalCapacity
            && networkHasNoProgress)
        {
            return ConveyorNetworkState.Deadlocked;
        }

        return longestStallSeconds >= Mathf.Max(0f, stallThresholdSeconds)
            ? ConveyorNetworkState.Stalled
            : ConveyorNetworkState.Running;
    }
}

[Serializable]
public sealed class PowerNodeSaveData
{
    public string buildingInstanceId = string.Empty;
    // Required current-format field: 0/missing is invalid, 1 connected, 2 disconnected.
    public int connectionState;
    public int priority = (int)PowerPriority.Production;
    public float storedPower;
    public float fuelSeconds;
    public float heat;
    public float fault;
    public bool breakerTripped;
    public int nextFuelOperationSequence = 1;
    public PowerFuelCommitSaveData pendingFuel = new PowerFuelCommitSaveData();
}

public enum PowerFuelCommitPhase
{
    None = 0,
    IntentRecorded = 1,
    OutcomePublished = 2
}

[Serializable]
public sealed class PowerFuelCommitSaveData
{
    public int phase;
    public int operationSequence;
    public string operationId = string.Empty;
    public string reasonCode = string.Empty;
    public string nodeId = string.Empty;
    public string destinationId = string.Empty;
    public string itemId = string.Empty;
    public int quantity;
    public float fuelSecondsBefore;
    public float fuelSecondsAfter;
    public List<string> sourceStackIds = new List<string>();
    public long inputMassGrams;
    public string commitId = string.Empty;
    public long outcomeOwnerRevision;

    public PowerFuelCommitSaveData Clone() => new PowerFuelCommitSaveData
    {
        phase = phase,
        operationSequence = operationSequence,
        operationId = operationId ?? string.Empty,
        reasonCode = reasonCode ?? string.Empty,
        nodeId = nodeId ?? string.Empty,
        destinationId = destinationId ?? string.Empty,
        itemId = itemId ?? string.Empty,
        quantity = quantity,
        fuelSecondsBefore = fuelSecondsBefore,
        fuelSecondsAfter = fuelSecondsAfter,
        sourceStackIds = new List<string>(sourceStackIds ?? new List<string>()),
        inputMassGrams = inputMassGrams,
        commitId = commitId ?? string.Empty,
        outcomeOwnerRevision = outcomeOwnerRevision
    };
}

[Serializable]
public sealed class DungeonPowerInfrastructureSaveData
{
    public const int CurrentVersion = 5;
    public int version = CurrentVersion;
    public List<PowerNodeSaveData> nodes = new List<PowerNodeSaveData>();
}

[Serializable]
public sealed class ManualWaterTransferSaveData
{
    public string operationId = string.Empty;
    public string physicalCommitId = string.Empty;
    public string requestFingerprint = string.Empty;
    public string destinationId = string.Empty;
    public int operationSequence;
    public bool immediateConsumption;
    public float requestedWaterUnits;
    public int transferredWaterUnits;
    public long inputMassGrams;
    public bool fluidStateApplied;
    public List<string> sourceStackIds = new List<string>();

    public ManualWaterTransferSaveData Clone() => new ManualWaterTransferSaveData
    {
        operationId = operationId,
        physicalCommitId = physicalCommitId,
        requestFingerprint = requestFingerprint,
        destinationId = destinationId,
        operationSequence = operationSequence,
        immediateConsumption = immediateConsumption,
        requestedWaterUnits = requestedWaterUnits,
        transferredWaterUnits = transferredWaterUnits,
        inputMassGrams = inputMassGrams,
        fluidStateApplied = fluidStateApplied,
        sourceStackIds = new List<string>(sourceStackIds ?? new List<string>())
    };
}

public enum ContainerWaterFeedCommitPhase
{
    None = 0,
    IntentRecorded = 1,
    OutcomePublished = 2
}

public static class FluidPhysicalOperationIdentity
{
    public const string ManualReserveReasonCode =
        "manual-water-to-fluid-reserve";
    public const string ContainerFeedReasonCode =
        "container-water-to-fluid-network";

    public static string FormatImmediateManualWaterOperationId(
        string nodeId,
        int sequence) =>
        $"manual-water-immediate:{nodeId}:{sequence:D8}";

    public static string FormatContainerFeedOperationId(
        string nodeId,
        int sequence) =>
        $"container-water-feed:{nodeId}:{sequence:D8}";
}

[Serializable]
public sealed class ContainerWaterFeedCommitSaveData
{
    public int phase;
    public int operationSequence;
    public string operationId = string.Empty;
    public string reasonCode = string.Empty;
    public string requestFingerprint = string.Empty;
    public string physicalCommitId = string.Empty;
    public string nodeId = string.Empty;
    public string networkId = string.Empty;
    public string destinationId = string.Empty;
    public string itemId = string.Empty;
    public int quantity;
    public float waterAmount;
    public long inputMassGrams;
    public List<string> sourceStackIds = new List<string>();

    public ContainerWaterFeedCommitSaveData Clone() =>
        new ContainerWaterFeedCommitSaveData
        {
            phase = phase,
            operationSequence = operationSequence,
            operationId = operationId ?? string.Empty,
            reasonCode = reasonCode ?? string.Empty,
            requestFingerprint = requestFingerprint ?? string.Empty,
            physicalCommitId = physicalCommitId ?? string.Empty,
            nodeId = nodeId ?? string.Empty,
            networkId = networkId ?? string.Empty,
            destinationId = destinationId ?? string.Empty,
            itemId = itemId ?? string.Empty,
            quantity = quantity,
            waterAmount = waterAmount,
            inputMassGrams = inputMassGrams,
            sourceStackIds = new List<string>(
                sourceStackIds ?? new List<string>())
        };
}

[Serializable]
public sealed class FluidNodeSaveData
{
    public string buildingInstanceId = string.Empty;
    public float cleanWater;
    public float unsafeWater;
    public float foulWater;
    public float wastewater;
    public float blockage;
    public float leak;
    public float processorWork;
    public float manualWaterReserve;
    public int nextImmediateManualWaterOperationSequence = 1;
    public List<ManualWaterTransferSaveData> pendingManualWaterTransfers =
        new List<ManualWaterTransferSaveData>();
    public int nextContainerFeedOperationSequence = 1;
    public ContainerWaterFeedCommitSaveData pendingContainerFeed =
        new ContainerWaterFeedCommitSaveData();
    public WaterContainerTransferMode transferMode;
    public float transferWork;
    public bool frozenPipeLatched;
    public string frozenPipeOccurrenceInstanceId = string.Empty;
    public int nextAutonomousOutcomeSequence = 1;
    public List<FluidAutonomousOutcomeSaveData> pendingAutonomousOutcomes =
        new List<FluidAutonomousOutcomeSaveData>();
    public float leakEpisodeStartCleanWater;
    public float leakEpisodeStartUnsafeWater;
    public float leakEpisodeStartFoulWater;
    public float leakEpisodeCleanLoss;
    public float leakEpisodeUnsafeLoss;
    public float leakEpisodeFoulLoss;
    public float leakEpisodeFilthAmount;
    public List<string> leakEpisodeFilthIds = new List<string>();
}

[Serializable]
public sealed class FluidAutonomousOutcomeSaveData
{
    public int sequence;
    public IndustrialTransitionFactData fact = new();
}

[Serializable]
public sealed class DungeonFluidInfrastructureSaveData
{
    public const int CurrentVersion = 9;
    public int version = CurrentVersion;
    public List<FluidNodeSaveData> nodes = new List<FluidNodeSaveData>();
}

[Serializable]
public sealed class ConveyorFilterSaveData
{
    public List<string> itemIds = new List<string>();
    public List<int> stockCategories = new List<int>();
    public List<string> materialIds = new List<string>();
    public bool allowForbidden;
    public bool filterQuality;
    public int minimumQuality = (int)CombatEquipmentQuality.Awful;
    public int maximumQuality = (int)CombatEquipmentQuality.Mythic;
    public bool filterFreshness;
    public float minimumFreshness01;
    public float maximumFreshness01 = 1f;
    public bool allowContaminated = true;
}

[Serializable]
public sealed class ConveyorPayloadSaveData
{
    public string payloadId = string.Empty;
    public string itemStackId = string.Empty;
    public string segmentBuildingInstanceId = string.Empty;
    public string previousBuildingInstanceId = string.Empty;
    public string destinationId = string.Empty;
    public float progress;
    public float lastMovedAt;
    public float stalledSince;
    public int routeVersion;
    public ConveyorStallReason stallReason;
    public bool overflowApproved;
}

[Serializable]
public sealed class ConveyorNodeSaveData
{
    public string buildingInstanceId = string.Empty;
    public bool enabled = true;
    public string destinationId = string.Empty;
    public ConveyorOverflowPolicy overflowPolicy =
        ConveyorOverflowPolicy.ReserveWarehouseThenLoose;
    public string reserveWarehouseId = string.Empty;
    public ConveyorFilterSaveData filter = new ConveyorFilterSaveData();
}

[Serializable]
public sealed class DungeonConveyorInfrastructureSaveData
{
    public const int CurrentVersion = 4;
    public int version = CurrentVersion;
    public int nextPayloadSequence = 1;
    public List<ConveyorNodeSaveData> nodes =
        new List<ConveyorNodeSaveData>();
    public List<ConveyorPayloadSaveData> payloads =
        new List<ConveyorPayloadSaveData>();
}

public sealed class PowerNodeSnapshot
{
    public BuildingInstanceId BuildingId { get; set; }
    public string NetworkId { get; set; } = string.Empty;
    public PowerPriority Priority { get; set; }
    public bool Powered { get; set; }
    public bool BreakerTripped { get; set; }
    public bool HasControllableConnection { get; set; }
    public bool ConnectionEnabled { get; set; }
    public float MaximumThroughput { get; set; }
    public float ProductionPerSecond { get; set; }
    public float DemandPerSecond { get; set; }
    public float SuppliedFraction { get; set; }
    public float StoredPower { get; set; }
    public float StorageCapacity { get; set; }
    public float Heat { get; set; }
    public float Fault { get; set; }
}

public sealed class PowerNetworkSnapshot
{
    public string NetworkId { get; set; } = string.Empty;
    public float ProductionPerSecond { get; set; }
    public float DemandPerSecond { get; set; }
    public float SuppliedPerSecond { get; set; }
    public float NominalAvailableSourcePerSecond { get; set; }
    public float AvailableSourcePerSecond { get; set; }
    public float AvailableSourceMultiplier { get; set; } = 1f;
    public string CapacitySourceOccurrenceInstanceId { get; set; } = string.Empty;
    public string CapacitySourceDefinitionId { get; set; } = string.Empty;
    public string CapacitySourceDisplayName { get; set; } = string.Empty;
    public int CapacitySourceRemainingDays { get; set; }
    public float StoredPower { get; set; }
    public float StorageCapacity { get; set; }
    public bool Tripped { get; set; }
    public IReadOnlyList<PowerNodeSnapshot> Nodes { get; set; } =
        Array.Empty<PowerNodeSnapshot>();
}

public sealed class WaterTransferFacilitySnapshot
{
    public BuildingInstanceId BuildingId { get; set; }
    public WaterContainerTransferMode Mode { get; set; }
    public bool Powered { get; set; }
    public float Progress01 { get; set; }
    public InfrastructureStatus Status { get; set; }
}

public sealed class ConveyorPayloadSnapshot
{
    public string PayloadId { get; set; } = string.Empty;
    public ItemStackId StackId { get; set; }
    public string ItemId { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public BuildingInstanceId SegmentBuildingId { get; set; }
    public string DestinationId { get; set; } = string.Empty;
    public float Progress { get; set; }
    public float StalledSeconds { get; set; }
    public ConveyorStallReason StallReason { get; set; }
}

public sealed class ConveyorNodeSnapshot
{
    public BuildingInstanceId BuildingId { get; set; }
    public int Capacity { get; set; }
    public bool Enabled { get; set; }
    public string DestinationId { get; set; } = string.Empty;
    public ConveyorOverflowPolicy OverflowPolicy { get; set; }
    public string ReserveWarehouseId { get; set; } = string.Empty;
    public ConveyorFilterCriteria Filter { get; set; } =
        new ConveyorFilterCriteria();
}

public sealed class ConveyorNetworkSnapshot
{
    public string NetworkId { get; set; } = string.Empty;
    public ConveyorNetworkState State { get; set; }
    public int PayloadCount { get; set; }
    public int Capacity { get; set; }
    public bool IsCyclic { get; set; }
    public float LongestStallSeconds { get; set; }
    public ConveyorStallReason PrimaryReason { get; set; }
    public BuildingInstanceId PlannedOverflowBuildingId { get; set; }
    public IReadOnlyList<ConveyorPayloadSnapshot> Payloads { get; set; } =
        Array.Empty<ConveyorPayloadSnapshot>();
    public IReadOnlyList<ConveyorNodeSnapshot> Nodes { get; set; } =
        Array.Empty<ConveyorNodeSnapshot>();
}

public readonly struct InfrastructureCommandResult
{
    public InfrastructureCommandResult(bool succeeded, DomainFailure failure)
    {
        Succeeded = succeeded;
        Failure = failure;
    }

    public bool Succeeded { get; }
    public DomainFailure Failure { get; }

    public static InfrastructureCommandResult Success() =>
        new InfrastructureCommandResult(true, DomainFailure.None);

    public static InfrastructureCommandResult Failed(
        FailureCode code,
        params string[] parameters) =>
        new InfrastructureCommandResult(
            false,
            new DomainFailure(code, parameters));
}

public interface IPowerInfrastructureQuery
{
    int Version { get; }
    IReadOnlyList<PowerNetworkSnapshot> Networks { get; }
    bool IsPowered(BuildableObject building);
    bool TryGetNode(BuildableObject building, out PowerNodeSnapshot snapshot);
}

public interface IPowerInfrastructureCommand
{
    InfrastructureCommandResult SetConnectionEnabled(BuildableObject building, bool enabled);
    InfrastructureCommandResult SetPriority(
        BuildableObject building,
        PowerPriority priority);
    InfrastructureCommandResult ResetBreaker(BuildableObject building);
}

public interface IPowerInfrastructurePersistence
{
    DungeonPowerInfrastructureSaveData Capture();
    ElectricalNetworkRestoreCandidate PrepareRestore(
        DungeonPowerInfrastructureSaveData snapshot);
    void Restore(ElectricalNetworkRestoreCandidate candidate);
}

public interface IFluidInfrastructureQuery
{
    int Version { get; }
    IReadOnlyList<FluidNetworkSnapshot> Networks { get; }
    bool TryGetNetwork(
        BuildableObject building,
        out FluidNetworkSnapshot snapshot);
    IReadOnlyList<WaterTransferFacilitySnapshot> WaterTransfers { get; }
    bool TryGetMaintenance(
        BuildableObject building,
        out float blockage,
        out float leak);
    bool TryGetWaterCondition(
        BuildableObject building,
        out BuildingWaterConditionSnapshot snapshot);
}

public readonly struct BuildingWaterConditionSnapshot
{
    public BuildingWaterConditionSnapshot(
        BuildingInstanceId buildingId,
        string sourceOccurrenceInstanceId,
        string sourceDefinitionId,
        string sourceDisplayName,
        int sourceRemainingDays,
        bool hasObservedTemperature,
        float observedTemperatureC,
        bool frozen,
        bool recovering,
        float throughputMultiplier,
        float freezeThresholdC,
        float recoveryThresholdC)
    {
        BuildingId = buildingId;
        SourceOccurrenceInstanceId = sourceOccurrenceInstanceId ?? string.Empty;
        SourceDefinitionId = sourceDefinitionId ?? string.Empty;
        SourceDisplayName = sourceDisplayName ?? string.Empty;
        SourceRemainingDays = sourceRemainingDays;
        HasObservedTemperature = hasObservedTemperature;
        ObservedTemperatureC = observedTemperatureC;
        Frozen = frozen;
        Recovering = recovering;
        ThroughputMultiplier = throughputMultiplier;
        FreezeThresholdC = freezeThresholdC;
        RecoveryThresholdC = recoveryThresholdC;
    }

    public BuildingInstanceId BuildingId { get; }
    public string SourceOccurrenceInstanceId { get; }
    public string SourceDefinitionId { get; }
    public string SourceDisplayName { get; }
    public int SourceRemainingDays { get; }
    public bool HasObservedTemperature { get; }
    public float ObservedTemperatureC { get; }
    public bool Frozen { get; }
    public bool Recovering { get; }
    public float ThroughputMultiplier { get; }
    public float FreezeThresholdC { get; }
    public float RecoveryThresholdC { get; }
    public bool HasSeasonalSource =>
        !string.IsNullOrEmpty(SourceOccurrenceInstanceId);
    public bool IsThroughputReduced => ThroughputMultiplier < 0.9999f;
}

public interface IFluidInfrastructureTransaction
{
    bool TryConsume(
        BuildableObject consumer,
        WorldWaterQuality minimumQuality,
        float amount,
        out WorldWaterQuality consumedQuality,
        out DomainFailure failure);
    bool CanConsume(
        BuildableObject consumer,
        WorldWaterQuality minimumQuality,
        float amount,
        out DomainFailure failure);
    bool TryAdd(
        BuildableObject producer,
        WorldWaterQuality quality,
        float amount,
        out float accepted);
    bool TryConsumeManualContainer(
        BuildableObject consumer,
        string destinationId,
        float amount,
        out DomainFailure failure);
    bool TryRequestManualContainerSupply(
        BuildableObject consumer, string destinationId, float amount,
        out int requested, out DomainFailure failure);
}

public readonly struct FluidInfrastructureMutationToken
{
    internal FluidInfrastructureMutationToken(
        FluidNetworkAggregateState before,
        int expectedMutatedVersion)
    {
        Before = before;
        ExpectedMutatedVersion = expectedMutatedVersion;
    }

    internal FluidNetworkAggregateState Before { get; }
    internal int ExpectedMutatedVersion { get; }
    public bool IsValid => Before != null && ExpectedMutatedVersion >= 0;
}

public interface IFluidInfrastructureMutationTransaction
{
    FluidInfrastructureMutationToken CaptureMutation();
    void RestoreMutation(in FluidInfrastructureMutationToken token);
}

public interface IManualWaterAvailabilityQuery
{
    bool CanConsumeManualContainer(
        BuildableObject consumer,
        string destinationId,
        float amount,
        out DomainFailure failure);
}

public readonly struct ManualWaterTransferReceipt
{
    internal ManualWaterTransferReceipt(ManualWaterTransferState state)
    {
        OperationId = state?.OperationId ?? string.Empty;
        PhysicalCommitId = state?.PhysicalCommitId ?? string.Empty;
        RequestFingerprint = state?.RequestFingerprint ?? string.Empty;
        DestinationId = state?.DestinationId ?? string.Empty;
        OperationSequence = state?.OperationSequence ?? 0;
        ImmediateConsumption = state?.ImmediateConsumption == true;
        RequestedWaterUnits = state?.RequestedWaterUnits ?? 0f;
        TransferredWaterUnits = state?.TransferredWaterUnits ?? 0;
        InputMassGrams = state?.InputMassGrams ?? 0L;
        FluidStateApplied = state?.FluidStateApplied == true;
        SourceStackIds = (state?.SourceStackIds ?? new List<string>()).ToArray();
    }

    public string OperationId { get; }
    public string PhysicalCommitId { get; }
    public string RequestFingerprint { get; }
    public string DestinationId { get; }
    public int OperationSequence { get; }
    public bool ImmediateConsumption { get; }
    public float RequestedWaterUnits { get; }
    public int TransferredWaterUnits { get; }
    public long InputMassGrams { get; }
    public bool FluidStateApplied { get; }
    public IReadOnlyList<string> SourceStackIds { get; }
    public bool IsValid => OperationId.Length > 0
        && DestinationId.Length > 0
        && RequestedWaterUnits >= 0f
        && TransferredWaterUnits >= 0
        && InputMassGrams >= 0L
        && (ImmediateConsumption
            ? OperationSequence > 0
            : OperationSequence == 0)
        && (TransferredWaterUnits == 0
            || (PhysicalCommitId.Length > 0
                && InputMassGrams > 0L
                && SourceStackIds.Count > 0));
}

public interface IManualWaterTransferTransaction
{
    bool TryStageManualWaterTransfer(
        BuildableObject consumer,
        string destinationId,
        float amount,
        string operationId,
        out ManualWaterTransferReceipt receipt,
        out DomainFailure failure);
    bool TryApplyStagedManualWaterTransfer(
        BuildableObject consumer,
        string operationId,
        out ManualWaterTransferReceipt receipt,
        out DomainFailure failure);
    bool AcknowledgeManualWaterTransfer(
        string operationId,
        out DomainFailure failure);
}

public readonly struct FluidNetworkBatchDemand
{
    public FluidNetworkBatchDemand(
        BuildableObject consumer,
        WorldWaterQuality minimumQuality,
        float cleanWater,
        float wastewater)
    {
        Consumer = consumer;
        MinimumQuality = minimumQuality;
        CleanWater = cleanWater;
        Wastewater = wastewater;
    }

    public BuildableObject Consumer { get; }
    public WorldWaterQuality MinimumQuality { get; }
    public float CleanWater { get; }
    public float Wastewater { get; }
}

public interface IFluidInfrastructureBatchTransaction
{
    bool TryCommitBatch(
        IReadOnlyList<FluidNetworkBatchDemand> demands,
        out DomainFailure failure);
}

public interface IFluidWastewaterTransaction
{
    bool TryAddWastewater(
        BuildableObject fixture,
        float amount,
        out float accepted,
        out DomainFailure failure);
    bool TryConsumeWastewater(
        BuildableObject processor,
        float amount,
        out float consumed);
    bool CanAcceptWastewater(
        BuildableObject fixture,
        float amount,
        out DomainFailure failure);
}

public interface IFluidInfrastructureCommand
{
    InfrastructureCommandResult SetWaterTransferMode(
        BuildableObject building,
        WaterContainerTransferMode mode);
    InfrastructureCommandResult ClearBlockage(BuildableObject building);
    InfrastructureCommandResult RepairLeak(BuildableObject building);
}

public interface IFluidInfrastructurePersistence
{
    DungeonFluidInfrastructureSaveData Capture();
    FluidNetworkRestoreCandidate PrepareRestore(
        DungeonFluidInfrastructureSaveData snapshot);
    void Restore(FluidNetworkRestoreCandidate candidate);
}

public enum WaterFixtureSupplyKind
{
    None = 0,
    Piped = 1,
    ManualContainer = 2,
    DryFallback = 3
}

public readonly struct WaterFixtureUseTicket
{
    public WaterFixtureUseTicket(
        BuildingInstanceId fixtureId,
        WaterFixtureSupplyKind supplyKind,
        float wastewaterAmount)
    {
        FixtureId = fixtureId;
        SupplyKind = supplyKind;
        WastewaterAmount = Mathf.Max(0f, wastewaterAmount);
    }

    public BuildingInstanceId FixtureId { get; }
    public WaterFixtureSupplyKind SupplyKind { get; }
    public float WastewaterAmount { get; }
    public bool IsValid =>
        FixtureId.IsValid
        && SupplyKind != WaterFixtureSupplyKind.None;
}

public interface IWaterFixtureUseRuntime
{
    bool TryRequestUseSupply(BuildableObject fixture, CharacterId protectedCharacterId,
        out DomainFailure failure);
    bool TryBeginUse(
        BuildableObject fixture,
        CharacterId protectedCharacterId,
        out WaterFixtureUseTicket ticket,
        out DomainFailure failure);
    void CompleteUse(
        BuildableObject fixture,
        WaterFixtureUseTicket ticket);
}

public interface IWaterFixtureUseQuery
{
    bool CanBeginWetUse(
        BuildableObject fixture,
        out DomainFailure failure);
    // Manual stock must cover earlier unadmitted visitors as well as this use.
    // Piped fixtures retain their existing live-network readiness policy.
    bool CanBeginWetUse(
        BuildableObject fixture,
        int requiredManualUses,
        out DomainFailure failure);
}

public interface IProcessFluidUseRuntime
{
    bool EnsureCycleSupply(
        BuildableObject facility,
        WorkTypeId workTypeId,
        out DomainFailure failure);
    bool TryConsumeCycle(
        BuildableObject facility,
        WorkTypeId workTypeId,
        out DomainFailure failure);
    bool TryConsumeCycle(
        BuildableObject facility,
        WorkTypeId workTypeId,
        float cleanWater,
        float wastewater,
        bool allowsManualWaterFallback,
        out DomainFailure failure);
    bool TryConsumeBatch(
        IReadOnlyList<ProcessFluidCycleDemand> demands,
        out DomainFailure failure);
    bool TryConsumeBatch(
        IReadOnlyList<ProcessFluidCycleDemand> demands,
        string operationId,
        out IReadOnlyList<ManualWaterTransferReceipt> manualTransfers,
        out IReadOnlyList<ProcessWastewaterComponent> wastewaterComponents,
        out DomainFailure failure);
    bool AcknowledgeManualTransfers(
        IReadOnlyList<string> operationIds,
        out DomainFailure failure);
}

public readonly struct ProcessFluidCycleDemand
{
    public ProcessFluidCycleDemand(
        BuildableObject facility,
        WorkTypeId workTypeId,
        float cleanWater,
        float wastewater,
        bool allowsManualWaterFallback,
        IReadOnlyList<ProcessWastewaterComponent> wastewaterComponents = null)
    {
        Facility = facility;
        WorkTypeId = workTypeId;
        CleanWater = cleanWater;
        Wastewater = wastewater;
        AllowsManualWaterFallback = allowsManualWaterFallback;
        WastewaterComponents = wastewaterComponents
            ?? Array.Empty<ProcessWastewaterComponent>();
    }

    public BuildableObject Facility { get; }
    public WorkTypeId WorkTypeId { get; }
    public float CleanWater { get; }
    public float Wastewater { get; }
    public bool AllowsManualWaterFallback { get; }
    public IReadOnlyList<ProcessWastewaterComponent> WastewaterComponents { get; }
}

public interface IConveyorInfrastructureQuery
{
    int Version { get; }
    IReadOnlyList<ConveyorNetworkSnapshot> Networks { get; }
    IReadOnlyList<ConveyorDestinationChoice> GetDestinationChoices(BuildableObject port);
    IReadOnlyList<ConveyorFilterChoice> GetItemFilterChoices();
    IReadOnlyList<ConveyorFilterChoice> GetMaterialFilterChoices();
    IReadOnlyList<StockCategory> GetStockCategoryFilterChoices();
    IReadOnlyList<ConveyorWarehouseChoice> GetReserveWarehouseChoices();
}

public readonly struct ConveyorFilterChoice
{
    public ConveyorFilterChoice(string id, string displayName)
    { Id = id; DisplayName = displayName; }
    public string Id { get; }
    public string DisplayName { get; }
}

public readonly struct ConveyorWarehouseChoice
{
    public ConveyorWarehouseChoice(string destinationId, string facilityId, long maximumMassGrams)
    { DestinationId = destinationId; FacilityId = facilityId; MaximumMassGrams = maximumMassGrams; }
    public string DestinationId { get; }
    public string FacilityId { get; }
    public long MaximumMassGrams { get; }
}

public readonly struct ConveyorDestinationChoice
{
    public ConveyorDestinationChoice(string destinationId, string ownerFacilityId,
        Vector2Int dropPosition, long maximumMassGrams)
    {
        DestinationId = destinationId;
        OwnerFacilityId = ownerFacilityId;
        DropPosition = dropPosition;
        MaximumMassGrams = maximumMassGrams;
    }
    public string DestinationId { get; }
    public string OwnerFacilityId { get; }
    public Vector2Int DropPosition { get; }
    public long MaximumMassGrams { get; }
}

public interface IConveyorPayloadTransaction
{
    bool TryLoadStack(
        ItemStackId stackId,
        BuildableObject inputPort,
        string destinationId,
        out string payloadId,
        out DomainFailure failure);
}

public interface IConveyorInfrastructureCommand
{
    InfrastructureCommandResult SetNodeEnabled(
        BuildableObject segment,
        bool enabled);
    InfrastructureCommandResult SetPortDestination(
        BuildableObject port,
        string destinationId);
    InfrastructureCommandResult SetOverflowPolicy(
        BuildableObject segment,
        ConveyorOverflowPolicy policy,
        string reserveWarehouseId);
    InfrastructureCommandResult SetFilter(
        BuildableObject segment,
        IReadOnlyList<string> itemIds,
        IReadOnlyList<StockCategory> stockCategories,
        bool allowForbidden);
    InfrastructureCommandResult SetAdvancedFilter(
        BuildableObject segment,
        ConveyorFilterCriteria criteria);
    InfrastructureCommandResult ApproveOverflow(string payloadId);
    void MarkTopologyDirty();
}

public interface IConveyorRoutingService
{
    bool TryFindRoute(
        BuildingInstanceId fromBuildingId,
        string destinationId,
        ItemStackId stackId,
        out IReadOnlyList<BuildingInstanceId> buildingIds,
        out ConveyorStallReason failureReason);
}

public interface IConveyorInfrastructurePersistence
{
    DungeonConveyorInfrastructureSaveData Capture();
    ConveyorRestoreState PrepareRestore(
        DungeonConveyorInfrastructureSaveData snapshot);
    void Restore(ConveyorRestoreState candidate);
}

public interface IAutomationInfrastructureQuery
{
    int Version { get; }
    IReadOnlyList<AutomationFacilitySnapshot> Facilities { get; }
    bool TryGetFacility(
        BuildableObject facility,
        out AutomationFacilitySnapshot snapshot);
    float GetWorkSpeedMultiplier(BuildableObject facility);
}

public interface IAutomationInfrastructureCommand
{
    InfrastructureCommandResult SetMode(
        BuildableObject facility,
        AutomationMode mode);
    InfrastructureCommandResult Maintain(BuildableObject facility, float amount);
}

public interface IAutomationInfrastructurePersistence
{
    DungeonAutomationSaveData Capture();
    AutomationRestoreCandidate PrepareRestore(
        DungeonAutomationSaveData snapshot);
    void Restore(AutomationRestoreCandidate candidate);
}
