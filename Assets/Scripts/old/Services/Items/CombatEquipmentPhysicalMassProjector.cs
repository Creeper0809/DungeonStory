using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Adapts validated runtime physical components into the immutable subject consumed by
/// the mass authority. The mass query never reads save DTOs directly.
/// </summary>
public static class PhysicalItemMassSubjectAdapter
{
    private const string StateJsonKey = "state-json";
    private static readonly Unity.Profiling.ProfilerMarker CreateMarker = new("PhysicalMass.Adapter.Create");
    private static readonly Unity.Profiling.ProfilerMarker ComponentSelectionMarker = new("PhysicalMass.Adapter.ComponentSelection");
    private static readonly Unity.Profiling.ProfilerMarker EquipmentDecodeMarker = new("PhysicalMass.Adapter.Equipment.Decode");
    private static readonly Unity.Profiling.ProfilerMarker EquipmentValidateMarker = new("PhysicalMass.Adapter.Equipment.Validate");
    private static readonly Unity.Profiling.ProfilerMarker EquipmentReservationFingerprintMarker = new("PhysicalMass.Adapter.Equipment.ReservationFingerprint");
    private static readonly Unity.Profiling.ProfilerMarker EquipmentComponentFingerprintMarker = new("PhysicalMass.Adapter.Equipment.ComponentFingerprint");
    private static readonly Unity.Profiling.ProfilerMarker ApparelMarker = new("PhysicalMass.Adapter.Apparel");
    private static readonly Unity.Profiling.ProfilerMarker ApparelDecodeMarker = new("PhysicalMass.Adapter.Apparel.Decode");
    private static readonly Unity.Profiling.ProfilerMarker ApparelComponentFingerprintMarker = new("PhysicalMass.Adapter.Apparel.ComponentFingerprint");
    private static readonly Unity.Profiling.ProfilerMarker ApparelReservationFingerprintMarker = new("PhysicalMass.Adapter.Apparel.ReservationFingerprint");
    private static readonly Unity.Profiling.ProfilerMarker UnitMassMarker = new("PhysicalMass.Value.Unit");
    private static readonly Unity.Profiling.ProfilerMarker ApparelMassMarker = new("PhysicalMass.Value.Apparel");

    public static PhysicalMassGrams GetUnitMass(
        IPhysicalItemMassQuery massQuery, ItemDefinitionId itemId, string itemInstanceId,
        IReadOnlyList<ItemInstanceComponentSaveData> components)
    {
        using var observation = UnitMassMarker.Auto();
        if (massQuery == null) throw new ArgumentNullException(nameof(massQuery));
        int apparelCount = 0;
        bool hasEquipment = false;
        ItemInstanceComponentSaveData apparel = null;
        for (int i = 0; i < (components?.Count ?? 0); i++)
        {
            var component = components[i];
            if (component == null) continue;
            if (component.componentTypeId == ItemInstanceComponentIds.Apparel)
            {
                apparel ??= component;
                apparelCount++;
            }
            else if (component.componentTypeId == ItemInstanceComponentIds.Equipment) hasEquipment = true;
        }
        if (apparelCount == 0)
            return massQuery.GetStackUnitMass(itemId, Create(massQuery, itemId, itemInstanceId, components));
        using var apparelObservation = ApparelMassMarker.Auto();
        if (hasEquipment)
            throw new InvalidOperationException($"Physical item '{itemId.Value}' cannot be equipment and apparel simultaneously.");
        if (PhysicalItemIds.TryGetEquipmentDefinitionId(itemId.Value, out _))
            throw new InvalidOperationException($"Combat-equipment physical item '{itemId.Value}' has no equipment component.");
        ValidateApparelComponent(itemId, itemInstanceId, apparelCount, apparel);
        // Apparel's prepared unit mass is definition-based; numeric readers do
        // not need the canonical subject or its reservation fingerprint.
        return massQuery.GetDefinitionUnitMass(itemId);
    }

    public static PhysicalItemMassSubject Create(
        IPhysicalItemMassQuery massQuery,
        ItemDefinitionId itemId,
        string itemInstanceId,
        IReadOnlyList<ItemInstanceComponentSaveData> components)
    {
        using var observation = CreateMarker.Auto();
        if (massQuery == null)
        {
            throw new ArgumentNullException(nameof(massQuery));
        }

        ItemInstanceComponentSaveData[] equipmentComponents, apparelComponents;
        using (ComponentSelectionMarker.Auto())
        {
            equipmentComponents = (components
                    ?? Array.Empty<ItemInstanceComponentSaveData>())
                .Where(component => component != null
                    && string.Equals(
                        component.componentTypeId,
                        ItemInstanceComponentIds.Equipment,
                        StringComparison.Ordinal))
                .ToArray();
            apparelComponents = (components
                    ?? Array.Empty<ItemInstanceComponentSaveData>())
                .Where(component => component != null
                    && string.Equals(
                        component.componentTypeId,
                        ItemInstanceComponentIds.Apparel,
                        StringComparison.Ordinal))
                .ToArray();

        }
        bool equipmentItem = PhysicalItemIds.TryGetEquipmentDefinitionId(
            itemId.Value,
            out _);
        if (equipmentComponents.Length > 0 && apparelComponents.Length > 0)
        {
            throw new InvalidOperationException(
                $"Physical item '{itemId.Value}' cannot be equipment and apparel simultaneously.");
        }
        if (equipmentComponents.Length == 0)
        {
            if (equipmentItem)
            {
                throw new InvalidOperationException(
                    $"Combat-equipment physical item '{itemId.Value}' has no equipment component.");
            }
            if (apparelComponents.Length > 0)
            {
                return CreateApparelSubject(
                    massQuery,
                    itemId,
                    itemInstanceId,
                    components,
                    apparelComponents);
            }
            if (WildlifeItemDefinitions.TryGetSpeciesIdFromCarcass(
                    itemId.Value,
                    out string carcassSpeciesId))
            {
                return CreateWildlifeCarcassSubject(
                    massQuery,
                    itemId,
                    carcassSpeciesId);
            }
            if (massQuery is IPackagedLotDefinitionQuery packagedLots
                && packagedLots.TryGetPackagedLot(
                    itemId,
                    out PackagedLotDefinitionSnapshot packagedLot))
            {
                return CreatePackagedLotSubject(itemId, packagedLot);
            }
            return string.IsNullOrEmpty(itemInstanceId)
                ? PhysicalItemMassSubject.ForDefinition(itemId)
                : new PhysicalItemMassSubject(
                    itemId,
                    itemInstanceId,
                    PhysicalItemMassSubjectKind.GenericDefinition,
                    Array.Empty<PhysicalItemComponentSnapshot>(),
                    string.Empty);
        }
        if (equipmentComponents.Length != 1 || !equipmentItem)
        {
            throw new InvalidOperationException(
                $"Physical item '{itemId.Value}' has an invalid equipment component cardinality.");
        }

        ItemInstanceComponentSaveData component = equipmentComponents[0];
        bool decoded;
        EquipmentPhysicalStatePayload payload;
        string error;
        using (EquipmentDecodeMarker.Auto())
            decoded = EquipmentItemStateCodec.TryDecodeFull(component, out payload, out error);
        if (!decoded)
        {
            throw new InvalidOperationException(
                $"Combat-equipment mass payload is invalid: {error}");
        }
        using (EquipmentValidateMarker.Auto())
            ValidatePayload(itemId, itemInstanceId, payload);

        string canonicalPayload = component.values?
            .SingleOrDefault(value => value != null
                && string.Equals(value.key, StateJsonKey, StringComparison.Ordinal)
                && value.kind == ItemStateValueKind.String)?
            .stringValue;
        if (string.IsNullOrWhiteSpace(canonicalPayload))
        {
            throw new InvalidOperationException(
                "Combat-equipment mass payload has no canonical state JSON.");
        }

        string lotFingerprint;
        using (EquipmentReservationFingerprintMarker.Auto())
            lotFingerprint = ItemReservationSignature.Create(itemId.Value, components);
        List<PhysicalItemMassContribution> massContributions = new(2);
        int attachedModuleCount = payload.attachedModules?.Count ?? 0;
        if (attachedModuleCount > 0)
        {
            massContributions.Add(new PhysicalItemMassContribution(
                (ItemDefinitionId)PhysicalItemIds.ForEquipmentModule(),
                attachedModuleCount));
        }

        LoadedAmmunitionBatch ammunition = payload.equipment.loadedAmmunition;
        if (ammunition != null && ammunition.remaining > 0)
        {
            massContributions.Add(new PhysicalItemMassContribution(
                (ItemDefinitionId)ammunition.ammunitionItemId,
                ammunition.remaining));
        }

        PhysicalMassGrams preparedUnitMass =
            CombatEquipmentPhysicalItemMassProjector.ResolveUnitMass(
                massQuery, itemId, attachedModuleCount, ammunition);

        string componentFingerprint;
        using (EquipmentComponentFingerprintMarker.Auto())
            componentFingerprint = component.ToCanonicalString();
        PhysicalItemComponentSnapshot snapshot = new(
            component.componentTypeId,
            component.schemaVersion,
            canonicalPayload,
            componentFingerprint,
            massContributions,
            preparedUnitMass);
        return new PhysicalItemMassSubject(
            itemId,
            itemInstanceId,
            PhysicalItemMassSubjectKind.CombatEquipment,
            new[] { snapshot },
            lotFingerprint);
    }

    private static PhysicalItemMassSubject CreatePackagedLotSubject(
        ItemDefinitionId itemId,
        PackagedLotDefinitionSnapshot packagedLot)
    {
        string payload = $"{packagedLot.TareMass.Value}:"
            + $"{(int)packagedLot.TareDisposition}:"
            + packagedLot.ContainerItemId.Value;
        PhysicalItemComponentSnapshot snapshot = new(
            PackagedLotPhysicalItemMassProjector.ComponentTypeId,
            PackagedLotPhysicalItemMassProjector.SchemaVersion,
            payload,
            $"{PackagedLotPhysicalItemMassProjector.ComponentTypeId}:{payload}",
            preparedUnitMass: packagedLot.TotalUnitMass);
        return new PhysicalItemMassSubject(
            itemId,
            string.Empty,
            PhysicalItemMassSubjectKind.PackagedLot,
            new[] { snapshot },
            snapshot.Fingerprint);
    }

    private static PhysicalItemMassSubject CreateWildlifeCarcassSubject(
        IPhysicalItemMassQuery massQuery,
        ItemDefinitionId itemId,
        string speciesId)
    {
        if (string.IsNullOrWhiteSpace(speciesId)
            || !string.Equals(speciesId, speciesId.Trim(), StringComparison.Ordinal)
            || !string.Equals(
                itemId.Value,
                WildlifeItemDefinitions.GetCarcassItemId(speciesId),
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Wildlife carcass '{itemId.Value}' has a non-canonical species identity.");
        }

        PhysicalMassGrams preparedUnitMass =
            massQuery.GetDefinitionUnitMass(itemId);
        string fingerprint =
            WildlifeCarcassPhysicalItemMassProjector.ComponentTypeId
            + ":"
            + speciesId;
        PhysicalItemComponentSnapshot snapshot = new(
            WildlifeCarcassPhysicalItemMassProjector.ComponentTypeId,
            WildlifeCarcassPhysicalItemMassProjector.SchemaVersion,
            speciesId,
            fingerprint,
            preparedUnitMass: preparedUnitMass);
        return new PhysicalItemMassSubject(
            itemId,
            string.Empty,
            PhysicalItemMassSubjectKind.WildlifeCarcass,
            new[] { snapshot },
            fingerprint);
    }

    private static PhysicalItemMassSubject CreateApparelSubject(
        IPhysicalItemMassQuery massQuery,
        ItemDefinitionId itemId,
        string itemInstanceId,
        IReadOnlyList<ItemInstanceComponentSaveData> components,
        IReadOnlyList<ItemInstanceComponentSaveData> apparelComponents)
    {
        using var observation = ApparelMarker.Auto();
        ValidateApparelComponent(itemId, itemInstanceId, apparelComponents.Count, apparelComponents[0]);
        string instanceId = itemInstanceId ?? string.Empty;
        ItemInstanceComponentSaveData component = apparelComponents[0];
        string canonicalPayload;
        using (ApparelComponentFingerprintMarker.Auto())
            canonicalPayload = component.ToCanonicalString();
        PhysicalMassGrams preparedUnitMass =
            massQuery.GetDefinitionUnitMass(itemId);
        PhysicalItemComponentSnapshot snapshot = new(
            component.componentTypeId,
            component.schemaVersion,
            canonicalPayload,
            canonicalPayload,
            preparedUnitMass: preparedUnitMass);
        string reservationFingerprint;
        using (ApparelReservationFingerprintMarker.Auto())
            reservationFingerprint = ItemReservationSignature.Create(
                itemId.Value, components, component, canonicalPayload);
        return new PhysicalItemMassSubject(
            itemId,
            instanceId,
            PhysicalItemMassSubjectKind.Apparel,
            new[] { snapshot },
            reservationFingerprint);
    }

    private static void ValidateApparelComponent(ItemDefinitionId itemId, string itemInstanceId,
        int apparelCount, ItemInstanceComponentSaveData component)
    {
        string instanceId = itemInstanceId ?? string.Empty;
        if (apparelCount != 1
            || instanceId.Length == 0
            || !string.Equals(instanceId, instanceId.Trim(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Apparel physical item '{itemId.Value}' has invalid component identity.");
        }

        bool validState;
        using (ApparelDecodeMarker.Auto())
            validState = component.schemaVersion == ApparelItemStateCodec.SchemaVersion
                && component.affectsStacking
                && ApparelItemStateCodec.TryRead(new[] { component }, out ApparelInstanceState state)
                && state != null && !string.IsNullOrWhiteSpace(state.apparelDefinitionId)
                && string.Equals(state.apparelDefinitionId, state.apparelDefinitionId.Trim(), StringComparison.Ordinal);
        if (!validState)
        {
            throw new InvalidOperationException(
                $"Apparel physical item '{itemId.Value}' has invalid canonical state.");
        }

    }

    internal static void ValidatePayload(
        ItemDefinitionId itemId,
        string itemInstanceId,
        EquipmentPhysicalStatePayload payload)
    {
        CombatEquipmentInstance equipment = payload?.equipment
            ?? throw new InvalidOperationException(
                "Combat-equipment mass payload has no equipment instance.");
        string instanceId = itemInstanceId ?? string.Empty;
        if (instanceId.Length == 0
            || !string.Equals(instanceId, instanceId.Trim(), StringComparison.Ordinal)
            || !string.Equals(equipment.instanceId, instanceId, StringComparison.Ordinal)
            || !string.Equals(
                PhysicalItemIds.ForEquipment(equipment.definitionId),
                itemId.Value,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Combat-equipment mass identity mismatch for '{itemId.Value}'.");
        }

        Dictionary<string, EquipmentModuleInstance> attached = new(
            StringComparer.Ordinal);
        foreach (EquipmentModuleInstance module in payload.attachedModules
                     ?? new List<EquipmentModuleInstance>())
        {
            if (module == null
                || string.IsNullOrWhiteSpace(module.instanceId)
                || !string.Equals(
                    module.instanceId,
                    module.instanceId.Trim(),
                    StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(module.definitionId)
                || !string.Equals(
                    module.definitionId,
                    module.definitionId.Trim(),
                    StringComparison.Ordinal)
                || !string.IsNullOrWhiteSpace(module.sourceStackId)
                || !string.Equals(
                    module.attachedEquipmentInstanceId,
                    equipment.instanceId,
                    StringComparison.Ordinal)
                || module.state != EquipmentModuleProcessState.Installed
                || !attached.TryAdd(module.instanceId, module))
            {
                throw new InvalidOperationException(
                    $"Combat-equipment '{equipment.instanceId}' has invalid attached-module mass state.");
            }
        }

        string[] slottedModuleIds = (equipment.moduleSlots
                ?? new List<EquipmentModuleSlotState>())
            .Where(slot => slot != null
                && !string.IsNullOrWhiteSpace(slot.moduleInstanceId))
            .Select(slot => slot.moduleInstanceId)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        string[] attachedModuleIds = attached.Keys
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        if (!slottedModuleIds.SequenceEqual(
                attachedModuleIds,
                StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Combat-equipment '{equipment.instanceId}' module slots do not match its physical payload.");
        }

        LoadedAmmunitionBatch ammunition = equipment.loadedAmmunition;
        if (ammunition != null
            && ammunition.remaining > 0
            && (string.IsNullOrWhiteSpace(ammunition.ammunitionItemId)
                || !string.Equals(
                    ammunition.ammunitionItemId,
                    ammunition.ammunitionItemId.Trim(),
                    StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Combat-equipment '{equipment.instanceId}' has non-canonical loaded ammunition.");
        }
    }
}

public sealed class CombatEquipmentPhysicalItemMassProjector :
    IPhysicalItemMassProjector
{
    // One gram composition for validated physical components and live equipment.
    // Quality, material presentation and evolution do not rewrite physical mass.
    public static PhysicalMassGrams ResolveUnitMass(
        IPhysicalItemMassQuery massQuery,
        ItemDefinitionId itemId,
        int attachedModuleCount,
        LoadedAmmunitionBatch ammunition)
    {
        if (massQuery == null) throw new ArgumentNullException(nameof(massQuery));
        if (attachedModuleCount < 0)
            throw new ArgumentOutOfRangeException(nameof(attachedModuleCount));
        if (ammunition != null && ammunition.remaining < 0)
            throw new InvalidOperationException("Equipment mass has negative ammunition.");

        PhysicalMassGrams mass = massQuery.GetDefinitionUnitMass(itemId);
        if (attachedModuleCount > 0)
            mass = mass.Add(massQuery.GetDefinitionUnitMass(
                (ItemDefinitionId)PhysicalItemIds.ForEquipmentModule()).Multiply(attachedModuleCount));
        if (ammunition != null && ammunition.remaining > 0)
            mass = mass.Add(massQuery.GetDefinitionUnitMass(
                (ItemDefinitionId)ammunition.ammunitionItemId).Multiply(ammunition.remaining));
        return mass;
    }

    public CombatEquipmentPhysicalItemMassProjector(
        IPhysicalItemDefinitionMassProjector definitions)
    {
        _ = definitions ?? throw new ArgumentNullException(nameof(definitions));
    }

    public PhysicalItemMassSubjectKind SubjectKind =>
        PhysicalItemMassSubjectKind.CombatEquipment;

    public PhysicalMassGrams GetUnitMass(PhysicalItemMassSubject subject)
    {
        if (subject == null
            || subject.Kind != SubjectKind
            || subject.Components.Count != 1)
        {
            throw new ArgumentException(
                "Combat-equipment mass requires one validated equipment component.",
                nameof(subject));
        }

        PhysicalItemComponentSnapshot component = subject.Components[0];
        if (!string.Equals(
                component.ComponentTypeId,
                ItemInstanceComponentIds.Equipment,
                StringComparison.Ordinal)
            || component.SchemaVersion != EquipmentItemStateCodec.CurrentSchemaVersion)
        {
            throw new InvalidOperationException(
                "Combat-equipment mass component type or schema is invalid.");
        }

        if (!component.PreparedUnitMass.HasValue)
        {
            throw new InvalidOperationException(
                "Combat-equipment mass subject has no prepared unit-mass authority.");
        }

        return component.PreparedUnitMass.Value;
    }
}
