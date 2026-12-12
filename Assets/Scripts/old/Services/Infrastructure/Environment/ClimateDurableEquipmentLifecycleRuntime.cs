using System;
using System.Collections.Generic;
using System.Linq;
using VContainer.Unity;

/// <summary>
/// Closes climate observation equipment slots when their owner tower
/// disappears or no longer owns the weather-observation capability. The common
/// durable slot runtime performs the carried-aware physical drain and save join.
/// </summary>
public sealed class ClimateDurableEquipmentLifecycleRuntime :
    IStartable,
    ITickable,
    IDungeonSaveCaptureGuard
{
    public const int WeatherTowerDefinitionId = 8851;
    public const string WeatherObservationWorkstationTag = "workstation:v19:weather-observation";

    private readonly IBuildingWorldQuery buildings;
    private readonly IDurableFacilityEquipmentSlotQuery slots;
    private readonly IDurableFacilityEquipmentSlotCommand commands;
    private string unresolvedFailure = string.Empty;

    public ClimateDurableEquipmentLifecycleRuntime(
        IBuildingWorldQuery buildings,
        IDurableFacilityEquipmentSlotQuery slots,
        IDurableFacilityEquipmentSlotCommand commands)
    {
        this.buildings = buildings
            ?? throw new ArgumentNullException(nameof(buildings));
        this.slots = slots ?? throw new ArgumentNullException(nameof(slots));
        this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    public string GuardId => "infrastructure.climate-durable-equipment-lifecycle";

    public void Start() => ReconcileLostOwners(validateWorld: true);

    public void Tick() => ReconcileLostOwners(validateWorld: false);

    public bool CanCapture(out string failureReason)
    {
        ReconcileLostOwners(validateWorld: true);
        failureReason = unresolvedFailure;
        return failureReason.Length == 0;
    }

    public void ValidateBeforeCapture()
    {
        if (CanCapture(out string failureReason))
            return;
        throw new InvalidOperationException(
            "Climate durable-equipment lifecycle has an unresolved conflict: "
            + failureReason);
    }

    private void ReconcileLostOwners(bool validateWorld)
    {
        unresolvedFailure = string.Empty;
        DurableFacilityEquipmentSlotSnapshot[] activeSlots = slots.CaptureAll()
            .Where(value => value != null
                && value.LifecyclePhase ==
                DurableFacilityEquipmentSlotLifecyclePhase.Active
                && string.Equals(
                    value.PolicyId,
                    ClimateDurableEquipmentPolicySource.PolicyId,
                    StringComparison.Ordinal))
            .OrderBy(value => value.AssignmentSequence)
            .ToArray();
        if (!validateWorld && activeSlots.Length == 0) return;

        IReadOnlyList<BuildableObject> current = buildings.Buildings ?? Array.Empty<BuildableObject>();
        var byId = new Dictionary<string, BuildableObject>(current.Count, StringComparer.Ordinal);
        for (int index = 0; index < current.Count; index++)
        {
            BuildableObject facility = current[index];
            if (facility == null || facility.isDestroy) continue;
            if (!byId.TryAdd(facility.RequirePersistentInstanceId().Value, facility))
            {
                unresolvedFailure = "climate-durable-equipment-live-facility-id-duplicate";
                return;
            }
        }

        foreach (DurableFacilityEquipmentSlotSnapshot slot in activeSlots)
        {
            if (!byId.TryGetValue(
                    slot.OwnerFacilityId.Value,
                    out BuildableObject facility))
            {
                Close(slot, "climate-observation-tower-lost");
                continue;
            }
            if (!IsWeatherObservationTower(facility))
            {
                Close(slot, "climate-observation-capability-removed");
            }
        }
    }

    internal static bool IsWeatherObservationTower(BuildableObject facility) =>
        facility != null
        && !facility.isDestroy
        && facility.BuildingData != null
        && string.Equals(facility.BuildingData.GetProductionWorkstationAbility()?.WorkstationTag,
            WeatherObservationWorkstationTag, StringComparison.Ordinal);

    private void Close(
        DurableFacilityEquipmentSlotSnapshot slot,
        string reasonCode)
    {
        DurableFacilityEquipmentSlotResult result = commands.TryClose(
            slot.Key,
            reasonCode);
        if (result.Status == DurableFacilityEquipmentSlotStatus.Conflict)
        {
            unresolvedFailure = string.IsNullOrWhiteSpace(result.FailureReason)
                ? "climate-durable-equipment-lifecycle-close-conflict"
                : result.FailureReason;
        }
    }
}
