using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using Unity.Profiling;

internal sealed class CharacterBodyHealthStateRules
{
    private static readonly ProfilerMarker EnsurePartsMarker = new("Anatomy.StateRules.EnsureParts");
    private static readonly ProfilerMarker PhysicalCapacityMarker = new("Anatomy.StateRules.PhysicalCapacity");
    private static readonly ProfilerMarker EnsureAnatomyMarker = new("Anatomy.StateRules.EnsureAnatomy");
    private static readonly ProfilerMarker BuildSnapshotMarker = new("Anatomy.StateRules.BuildSnapshot");
    private static readonly ProfilerMarker BuildProfileMarker = new("Anatomy.StateRules.BuildSnapshot.Profile");
    private static readonly ProfilerMarker BuildIndexMarker = new("Anatomy.StateRules.BuildSnapshot.NodeIndex");
    private static readonly ProfilerMarker BuildNumbersMarker = new("Anatomy.StateRules.BuildSnapshot.Numbers");
    private static readonly ProfilerMarker BuildCloneMarker = new("Anatomy.StateRules.BuildSnapshot.CloneNodes");
    private static readonly ProfilerMarker BuildAssembleMarker = new("Anatomy.StateRules.BuildSnapshot.Assemble");
    private readonly IAnatomyProfileCatalog anatomyProfiles;

    public CharacterBodyHealthStateRules(IAnatomyProfileCatalog anatomyProfiles)
    {
        this.anatomyProfiles = anatomyProfiles
            ?? throw new ArgumentNullException(nameof(anatomyProfiles));
    }

    public AnatomyProfileDefinition ResolveForSpecies(string speciesTag)
    {
        return anatomyProfiles.GetForSpecies(speciesTag);
    }

    public AnatomyProfileDefinition ResolveForActor(CharacterActor actor)
    {
        string profileId = actor?.profile?.GetAnatomyProfileId();
        if (string.IsNullOrWhiteSpace(profileId))
            return ResolveForSpecies(actor?.SpeciesTag);
        return anatomyProfiles.TryGet(profileId, out AnatomyProfileDefinition profile)
            ? profile
            : throw new InvalidOperationException($"Unknown authored anatomy profile '{profileId}'.");
    }

    public bool TryResolveProfile(
        string profileId,
        out AnatomyProfileDefinition profile) =>
        anatomyProfiles.TryGet(profileId, out profile);

    public void EnsureParts(CharacterBodyHealthState state)
    {
        using var partsScope = EnsurePartsMarker.Auto();
        state.parts ??= new List<CharacterBodyPartHealthState>();
        EnsurePart(state, CombatBodyPart.Head, 18f);
        EnsurePart(state, CombatBodyPart.Torso, 45f);
        EnsurePart(state, CombatBodyPart.LeftArm, 22f);
        EnsurePart(state, CombatBodyPart.RightArm, 22f);
        EnsurePart(state, CombatBodyPart.LeftLeg, 26f);
        EnsurePart(state, CombatBodyPart.RightLeg, 26f);
    }

    public void EnsurePart(CharacterBodyHealthState state, CombatBodyPart bodyPart, float maxHealth)
    {
        if (state.parts == null) throw new ArgumentNullException("source");
        CharacterBodyPartHealthState part = null;
        foreach (CharacterBodyPartHealthState candidate in state.parts)
        {
            if (candidate.bodyPart != bodyPart) continue;
            part = candidate;
            break;
        }
        if (part == null)
        {
            state.parts.Add(new CharacterBodyPartHealthState
            {
                bodyPart = bodyPart,
                maxHealth = maxHealth,
                currentHealth = maxHealth
            });
            return;
        }

        part.maxHealth = Mathf.Max(1f, part.maxHealth);
        part.currentHealth = Mathf.Clamp(part.currentHealth, 0f, part.maxHealth);
        part.bleedingPerSecond = Mathf.Max(0f, part.bleedingPerSecond);
    }

    public CharacterBodyHealthSnapshot BuildSnapshot(CharacterBodyHealthState state)
    {
        CharacterBodyPartHealthState head = state.parts.First(part => part.bodyPart == CombatBodyPart.Head);
        CharacterBodyPartHealthState torso = state.parts.First(part => part.bodyPart == CombatBodyPart.Torso);
        CharacterBodyPartHealthState leftArm = state.parts.First(part => part.bodyPart == CombatBodyPart.LeftArm);
        CharacterBodyPartHealthState rightArm = state.parts.First(part => part.bodyPart == CombatBodyPart.RightArm);
        CharacterBodyPartHealthState leftLeg = state.parts.First(part => part.bodyPart == CombatBodyPart.LeftLeg);
        CharacterBodyPartHealthState rightLeg = state.parts.First(part => part.bodyPart == CombatBodyPart.RightLeg);
        GetPhysicalCapacity(
            state,
            out float consciousness,
            out float manipulation,
            out float mobility);
        return new CharacterBodyHealthSnapshot(
            state.parts.Select(ClonePart).ToArray(),
            state.bloodLoss,
            state.suppression,
            consciousness,
            manipulation,
            mobility,
            state.downed);
    }

    public void UpdateDowned(CharacterBodyHealthState state)
    {
        GetPhysicalCapacity(
            state,
            out float consciousness,
            out _,
            out float mobility);
        if (state.downed)
        {
            state.downed = consciousness < 0.35f
                || mobility < 0.3f
                || state.bloodLoss >= 70f;
            return;
        }

        state.downed = consciousness < 0.25f || mobility < 0.2f;
    }

    public void GetPhysicalCapacity(
        CharacterBodyHealthState state,
        out float consciousness,
        out float manipulation,
        out float mobility)
    {
        using var capacity = PhysicalCapacityMarker.Auto();
        if (state.anatomyNodes != null && state.anatomyNodes.Count > 0)
        {
            AnatomyProfileDefinition profile = ResolveProfile(state.anatomyProfileId);
            bool aligned = EnsureAnatomyCore(state, profile);
            // Aligned live rows can be read directly. Legacy rows retain the
            // same first-match index as the full public projection.
            Dictionary<string, AnatomyNodeHealthState> nodesById = aligned
                ? null : CreateAnatomyNodeIndex(state);
            float mentalTotal = 0f, mentalWeight = 0f;
            float manipulationTotal = 0f, manipulationWeight = 0f;
            float mobilityTotal = 0f, mobilityWeight = 0f;
            const AnatomyFunction physical = AnatomyFunction.MentalMaintenance
                | AnatomyFunction.PrecisionManipulation | AnatomyFunction.PhysicalMobility;
            for (int i = 0; i < profile.Nodes.Count; i++)
            {
                AnatomyNodeDefinition definition = profile.Nodes[i];
                AnatomyFunction functions = definition.ExpandedFunctions;
                if ((functions & physical) == 0) continue;
                AnatomyNodeHealthState node;
                if (aligned) node = state.anatomyNodes[i];
                else nodesById.TryGetValue(definition.NodeId, out node);
                float weight = Mathf.Max(0.01f, definition.CapacityWeight);
                float efficiency = node?.FunctionalEfficiency ?? 0f;
                if ((functions & AnatomyFunction.MentalMaintenance) != 0)
                { mentalTotal += efficiency * weight; mentalWeight += weight; }
                if ((functions & AnatomyFunction.PrecisionManipulation) != 0)
                { manipulationTotal += efficiency * weight; manipulationWeight += weight; }
                if ((functions & AnatomyFunction.PhysicalMobility) != 0)
                { mobilityTotal += efficiency * weight; mobilityWeight += weight; }
            }
            float mental = PhysicalEfficiency(mentalTotal, mentalWeight, "mentalMaintenance");
            float precision = PhysicalEfficiency(manipulationTotal, manipulationWeight, "precisionManipulation");
            float movement = PhysicalEfficiency(mobilityTotal, mobilityWeight, "physicalMobility");
            float bloodFactor = Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f);
            if (float.IsNaN(bloodFactor) || float.IsInfinity(bloodFactor))
                throw new ArgumentOutOfRangeException("bloodLoss", state.bloodLoss,
                    "Physical capacity requires finite blood loss.");
            GetLegacySurfaceCapacity(
                state,
                out float surfaceConsciousness,
                out float surfaceManipulation,
                out float surfaceMobility);
            consciousness = Mathf.Min(mental, surfaceConsciousness) * bloodFactor;
            manipulation = Mathf.Min(precision, surfaceManipulation);
            mobility = Mathf.Min(movement, surfaceMobility);
            return;
        }

        GetLegacySurfaceCapacity(
            state,
            out consciousness,
            out manipulation,
            out mobility);
        consciousness *= Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f);
    }

    private static float PhysicalEfficiency(float weightedTotal, float totalWeight, string name)
    {
        float value = totalWeight > 0f ? Mathf.Max(0f, weightedTotal / totalWeight) : 1f;
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new ArgumentOutOfRangeException(name, value,
                "Functional capacity must be finite and non-negative.");
        return value;
    }

    public void GetLegacySurfaceCapacity(
        CharacterBodyHealthState state,
        out float consciousness,
        out float manipulation,
        out float mobility)
    {
        float head = 1f;
        float torso = 1f;
        float leftArm = 1f;
        float rightArm = 1f;
        float leftLeg = 1f;
        float rightLeg = 1f;

        for (int i = 0; i < state.parts.Count; i++)
        {
            CharacterBodyPartHealthState part = state.parts[i];
            if (part == null)
            {
                continue;
            }

            switch (part.bodyPart)
            {
                case CombatBodyPart.Head:
                    head = part.HealthRatio;
                    break;
                case CombatBodyPart.Torso:
                    torso = part.HealthRatio;
                    break;
                case CombatBodyPart.LeftArm:
                    leftArm = part.HealthRatio;
                    break;
                case CombatBodyPart.RightArm:
                    rightArm = part.HealthRatio;
                    break;
                case CombatBodyPart.LeftLeg:
                    leftLeg = part.HealthRatio;
                    break;
                case CombatBodyPart.RightLeg:
                    rightLeg = part.HealthRatio;
                break;
            }
        }

        consciousness = Mathf.Min(head, torso);
        manipulation = (leftArm + rightArm) * 0.5f;
        mobility = (leftLeg + rightLeg) * 0.5f;
    }

    public CharacterBodyHealthState CloneState(CharacterBodyHealthState source)
    {
        return new CharacterBodyHealthState
        {
            characterId = source.characterId ?? string.Empty,
            maxHealth = Mathf.Max(1f, source.maxHealth),
            currentHealth = Mathf.Clamp(
                source.currentHealth,
                0f,
                Mathf.Max(1f, source.maxHealth)),
            injurySeverity = Mathf.Clamp01(source.injurySeverity),
            anatomyProfileId = source.anatomyProfileId ?? string.Empty,
            parts = source.parts?.Select(ClonePart).ToList() ?? new List<CharacterBodyPartHealthState>(),
            anatomyNodes = source.anatomyNodes?.Select(CloneAnatomyNode).ToList()
                ?? new List<AnatomyNodeHealthState>(),
            bloodLoss = Mathf.Clamp(source.bloodLoss, 0f, 100f),
            suppression = Mathf.Clamp(source.suppression, 0f, 100f),
            burningDamagePerSecond = Mathf.Max(0f, source.burningDamagePerSecond),
            burningRemainingSeconds = Mathf.Max(0f, source.burningRemainingSeconds),
            sedationRatio = Mathf.Clamp01(source.sedationRatio),
            sedationRemainingSeconds = Mathf.Max(0f, source.sedationRemainingSeconds),
            manaBlockedRemainingSeconds = Mathf.Max(0f, source.manaBlockedRemainingSeconds),
            maxMana = Mathf.Max(1f, source.maxMana),
            currentMana = Mathf.Clamp(
                source.currentMana,
                0f,
                Mathf.Max(1f, source.maxMana)),
            downed = source.downed,
            lastDamageReason = source.lastDamageReason ?? string.Empty
        };
    }

    public CharacterBodyPartHealthState ClonePart(CharacterBodyPartHealthState source)
    {
        return new CharacterBodyPartHealthState
        {
            bodyPart = source.bodyPart,
            maxHealth = source.maxHealth,
            currentHealth = source.currentHealth,
            bleedingPerSecond = source.bleedingPerSecond
        };
    }

    public AnatomyProfileDefinition ResolveProfile(string profileId)
    {
        return anatomyProfiles.TryGet(profileId, out AnatomyProfileDefinition profile)
            ? profile
            : anatomyProfiles.GetDefaultHumanoid();
    }

    public void EnsureAnatomy(
        CharacterBodyHealthState state,
        AnatomyProfileDefinition profile)
        => EnsureAnatomyCore(state, profile);

    private bool EnsureAnatomyCore(
        CharacterBodyHealthState state,
        AnatomyProfileDefinition profile)
    {
        using var anatomyScope = EnsureAnatomyMarker.Auto();
        if (state == null || profile == null)
        {
            return false;
        }

        state.anatomyProfileId = profile.ProfileId;
        state.anatomyNodes ??= new List<AnatomyNodeHealthState>();
        // Live states normally retain the authored order. Check all identities
        // before taking this path: malformed/reordered/legacy rows still run
        // the original reconciliation, including its first-match semantics.
        bool aligned = HasAlignedAnatomyNodes(state, profile);
        if (aligned)
        {
            for (int index = 0; index < state.anatomyNodes.Count; index++)
                NormalizeAnatomyNode(state.anatomyNodes[index]);
            SyncAnatomySurfaceNodesFromLegacy(state);
            return true;
        }
        foreach (AnatomyNodeDefinition definition in profile.Nodes)
        {
            AnatomyNodeHealthState node = null;
            foreach (AnatomyNodeHealthState candidate in state.anatomyNodes)
                if (string.Equals(candidate.nodeId, definition.NodeId, StringComparison.Ordinal))
                { node = candidate; break; }
            if (node == null)
            {
                node = new AnatomyNodeHealthState
                {
                    nodeId = definition.NodeId,
                    maxHealth = definition.MaxHealth,
                    currentHealth = definition.MaxHealth,
                    installedPartKind = SurgicalPartKind.NaturalOrgan,
                    installedPartEfficiency = 1f
                };
                state.anatomyNodes.Add(node);
            }

            NormalizeAnatomyNode(node);
        }

        // Keep normalization free of a captured predicate on the aligned path.
        for (int index = state.anatomyNodes.Count - 1; index >= 0; index--)
        {
            AnatomyNodeHealthState node = state.anatomyNodes[index];
            if (node == null || !profile.TryGetNode(node.nodeId, out _))
                state.anatomyNodes.RemoveAt(index);
        }
        SyncAnatomySurfaceNodesFromLegacy(state);
        return false;
    }

    private static bool HasAlignedAnatomyNodes(
        CharacterBodyHealthState state, AnatomyProfileDefinition profile)
    {
        bool aligned = state.anatomyNodes.Count == profile.Nodes.Count;
        for (int index = 0; aligned && index < profile.Nodes.Count; index++)
        {
            AnatomyNodeHealthState node = state.anatomyNodes[index];
            AnatomyNodeDefinition definition = profile.Nodes[index];
            aligned = node != null && definition != null && string.Equals(
                node.nodeId, definition.NodeId, StringComparison.Ordinal)
                && profile.IsCanonicalNodeAt(index, definition);
        }
        return aligned;
    }

    private static void NormalizeAnatomyNode(AnatomyNodeHealthState node)
    {
        node.maxHealth = Mathf.Max(1f, node.maxHealth);
        node.currentHealth = Mathf.Clamp(node.currentHealth, 0f, node.maxHealth);
        node.bleedingPerSecond = Mathf.Max(0f, node.bleedingPerSecond);
        node.infection = Mathf.Clamp(node.infection, 0f, 100f);
        node.installedPartEfficiency = Mathf.Max(0f, node.installedPartEfficiency);
    }

    public AnatomyHealthSnapshot BuildAnatomySnapshot(CharacterBodyHealthState state)
        => BuildAnatomySnapshot(state, includeNodes: true);

    internal bool IsOwnedBy(IAnatomyProfileCatalog profiles) => ReferenceEquals(anatomyProfiles, profiles);

    internal AnatomyHealthSnapshot BuildAnatomyCapacitySnapshot(
        CharacterBodyHealthState state, bool anatomyPrepared = false)
        => BuildAnatomySnapshot(state, includeNodes: false, anatomyPrepared);

    private AnatomyHealthSnapshot BuildAnatomySnapshot(
        CharacterBodyHealthState state, bool includeNodes, bool anatomyPrepared = false)
    {
        using var buildScope = BuildSnapshotMarker.Auto();
        AnatomyProfileDefinition profile;
        using (BuildProfileMarker.Auto()) profile = ResolveProfile(state.anatomyProfileId);
        bool aligned = anatomyPrepared
            ? HasAlignedAnatomyNodes(state, profile)
            : EnsureAnatomyCore(state, profile);
        // An aligned profile has unique canonical identities. Legacy/reordered
        // states retain first-match lookup and numeric duplicate rejection.
        Dictionary<string, AnatomyNodeHealthState> nodesById;
        using (BuildIndexMarker.Auto())
            nodesById = aligned ? null : CreateAnatomyNodeIndex(state, rejectDuplicates: !includeNodes);
        float mentalMaintenanceTotal = 0f, mentalMaintenanceWeight = 0f;
        float visualDiscernmentTotal = 0f, visualDiscernmentWeight = 0f;
        float auditorySensingTotal = 0f, auditorySensingWeight = 0f;
        float respiratoryExchangeTotal = 0f, respiratoryExchangeWeight = 0f;
        float powerCirculationTotal = 0f, powerCirculationWeight = 0f;
        float intakeProcessingTotal = 0f, intakeProcessingWeight = 0f;
        float purificationProcessingTotal = 0f, purificationProcessingWeight = 0f;
        float vitalityResponseTotal = 0f, vitalityResponseWeight = 0f;
        float physicalPowerTotal = 0f, physicalPowerWeight = 0f;
        float precisionManipulationTotal = 0f, precisionManipulationWeight = 0f;
        float physicalMobilityTotal = 0f, physicalMobilityWeight = 0f;
        float communicationTotal = 0f, communicationWeight = 0f;
        float arcaneConductionTotal = 0f, arcaneConductionWeight = 0f;
        float immuneDefenseTotal = 0f, immuneDefenseWeight = 0f;
        using (BuildNumbersMarker.Auto())
        {
            for (int nodeIndex = 0; nodeIndex < profile.Nodes.Count; nodeIndex++)
            {
                AnatomyNodeDefinition definition = profile.Nodes[nodeIndex];
                AnatomyFunction functions = definition.ExpandedFunctions;
                if (functions == AnatomyFunction.None) continue;
                AnatomyNodeHealthState node;
                if (aligned) node = state.anatomyNodes[nodeIndex];
                else nodesById.TryGetValue(definition.NodeId, out node);
                float weight = Mathf.Max(0.01f, definition.CapacityWeight);
                float efficiency = node?.FunctionalEfficiency ?? 0f;
                // Keep the original multiply/add expression and local totals;
                // only node reads and the authored traversal are shared.
                if ((functions & AnatomyFunction.MentalMaintenance) != 0)
                { mentalMaintenanceTotal += efficiency * weight; mentalMaintenanceWeight += weight; }
                if ((functions & AnatomyFunction.VisualDiscernment) != 0)
                { visualDiscernmentTotal += efficiency * weight; visualDiscernmentWeight += weight; }
                if ((functions & AnatomyFunction.AuditorySensing) != 0)
                { auditorySensingTotal += efficiency * weight; auditorySensingWeight += weight; }
                if ((functions & AnatomyFunction.RespiratoryExchange) != 0)
                { respiratoryExchangeTotal += efficiency * weight; respiratoryExchangeWeight += weight; }
                if ((functions & AnatomyFunction.PowerCirculation) != 0)
                { powerCirculationTotal += efficiency * weight; powerCirculationWeight += weight; }
                if ((functions & AnatomyFunction.IntakeProcessing) != 0)
                { intakeProcessingTotal += efficiency * weight; intakeProcessingWeight += weight; }
                if ((functions & AnatomyFunction.PurificationProcessing) != 0)
                { purificationProcessingTotal += efficiency * weight; purificationProcessingWeight += weight; }
                if ((functions & AnatomyFunction.VitalityResponse) != 0)
                { vitalityResponseTotal += efficiency * weight; vitalityResponseWeight += weight; }
                if ((functions & AnatomyFunction.PhysicalPower) != 0)
                { physicalPowerTotal += efficiency * weight; physicalPowerWeight += weight; }
                if ((functions & AnatomyFunction.PrecisionManipulation) != 0)
                { precisionManipulationTotal += efficiency * weight; precisionManipulationWeight += weight; }
                if ((functions & AnatomyFunction.PhysicalMobility) != 0)
                { physicalMobilityTotal += efficiency * weight; physicalMobilityWeight += weight; }
                if ((functions & AnatomyFunction.Communication) != 0)
                { communicationTotal += efficiency * weight; communicationWeight += weight; }
                if ((functions & AnatomyFunction.ArcaneConduction) != 0)
                { arcaneConductionTotal += efficiency * weight; arcaneConductionWeight += weight; }
                if ((functions & AnatomyFunction.ImmuneDefense) != 0)
                { immuneDefenseTotal += efficiency * weight; immuneDefenseWeight += weight; }
            }
        }
        string profileId = profile.ProfileId;
        AnatomyNodeHealthState[] nodes;
        using (BuildCloneMarker.Auto())
            nodes = includeNodes ? state.anatomyNodes.Select(CloneAnatomyNode).ToArray()
                : Array.Empty<AnatomyNodeHealthState>();
        using (BuildAssembleMarker.Auto())
            return new AnatomyHealthSnapshot(
                profileId,
                nodes,
                (mentalMaintenanceWeight > 0f ? Mathf.Max(0f, mentalMaintenanceTotal / mentalMaintenanceWeight) : 1f),
                (visualDiscernmentWeight > 0f ? Mathf.Max(0f, visualDiscernmentTotal / visualDiscernmentWeight) : 1f),
                (auditorySensingWeight > 0f ? Mathf.Max(0f, auditorySensingTotal / auditorySensingWeight) : 1f),
                (respiratoryExchangeWeight > 0f ? Mathf.Max(0f, respiratoryExchangeTotal / respiratoryExchangeWeight) : 1f),
                (powerCirculationWeight > 0f ? Mathf.Max(0f, powerCirculationTotal / powerCirculationWeight) : 1f) * Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f),
                (intakeProcessingWeight > 0f ? Mathf.Max(0f, intakeProcessingTotal / intakeProcessingWeight) : 1f),
                (purificationProcessingWeight > 0f ? Mathf.Max(0f, purificationProcessingTotal / purificationProcessingWeight) : 1f),
                (vitalityResponseWeight > 0f ? Mathf.Max(0f, vitalityResponseTotal / vitalityResponseWeight) : 1f),
                (physicalPowerWeight > 0f ? Mathf.Max(0f, physicalPowerTotal / physicalPowerWeight) : 1f),
                (precisionManipulationWeight > 0f ? Mathf.Max(0f, precisionManipulationTotal / precisionManipulationWeight) : 1f),
                (physicalMobilityWeight > 0f ? Mathf.Max(0f, physicalMobilityTotal / physicalMobilityWeight) : 1f),
                (communicationWeight > 0f ? Mathf.Max(0f, communicationTotal / communicationWeight) : 1f),
                (arcaneConductionWeight > 0f ? Mathf.Max(0f, arcaneConductionTotal / arcaneConductionWeight) : 1f),
                (immuneDefenseWeight > 0f ? Mathf.Max(0f, immuneDefenseTotal / immuneDefenseWeight) : 1f));
    }

    private static Dictionary<string, AnatomyNodeHealthState> CreateAnatomyNodeIndex(
        CharacterBodyHealthState state, bool rejectDuplicates = false)
    {
        var nodesById = new Dictionary<string, AnatomyNodeHealthState>(
            state.anatomyNodes.Count, StringComparer.Ordinal);
        foreach (AnatomyNodeHealthState node in state.anatomyNodes)
        {
            // Numeric reads previously rejected duplicate rows in their detached index.
            if ((rejectDuplicates && !string.IsNullOrWhiteSpace(node.nodeId))
                || !nodesById.ContainsKey(node.nodeId)) nodesById.Add(node.nodeId, node);
        }
        return nodesById;
    }

    public float CalculateFunctionEfficiency(
        CharacterBodyHealthState state,
        AnatomyProfileDefinition profile,
        AnatomyFunction function,
        float defaultValue)
    {
        float weightedTotal = 0f;
        float totalWeight = 0f;
        foreach (AnatomyNodeDefinition definition in profile.Nodes)
        {
            if ((definition.ExpandedFunctions & function) == 0)
            {
                continue;
            }

            AnatomyNodeHealthState node = FindAnatomyNode(state, definition.NodeId);
            float weight = Mathf.Max(0.01f, definition.CapacityWeight);
            weightedTotal += (node?.FunctionalEfficiency ?? 0f) * weight;
            totalWeight += weight;
        }

        return totalWeight > 0f
            ? Mathf.Max(0f, weightedTotal / totalWeight)
            : Mathf.Max(0f, defaultValue);
    }

    public float GetStateBleeding(CharacterBodyHealthState state)
    {
        if (state.anatomyNodes != null && state.anatomyNodes.Count > 0)
        {
            return state.anatomyNodes.Sum(node =>
                Mathf.Max(0f, node.bleedingPerSecond));
        }

        return state.parts.Sum(part =>
            Mathf.Max(0f, part.bleedingPerSecond));
    }

    public void ApplyLegacyDamageToAnatomy(
        CharacterBodyHealthState state,
        CombatBodyPart bodyPart,
        float damage,
        float bleeding)
    {
        string nodeId = GetSurfaceNodeId(state.anatomyProfileId, bodyPart);
        AnatomyNodeHealthState node = FindAnatomyNode(state, nodeId);
        if (node == null)
        {
            return;
        }

        node.currentHealth = Mathf.Max(0f, node.currentHealth - damage);
        node.bleedingPerSecond += Mathf.Max(0f, bleeding);
        SyncLegacySurfaceNode(state, node.nodeId);
    }

    public float HealSurfaceParts(
        CharacterBodyHealthState state,
        float amount,
        bool stopBleeding)
    {
        float remaining = Mathf.Max(0f, amount);
        float restoredTotal = 0f;
        if (state.anatomyNodes != null && state.anatomyNodes.Count > 0)
        {
            // Spend the budget once per authoritative surface, not once per
            // compatibility alias. Internal/missing organs are not regenerated.
            var surfaces = state.parts
                .Select(part => GetSurfaceNodeId(state.anatomyProfileId, part.bodyPart))
                .Distinct(StringComparer.Ordinal)
                .Select(id => FindAnatomyNode(state, id))
                .Where(node => node != null && !node.missing)
                .OrderBy(node => node.HealthRatio);
            foreach (AnatomyNodeHealthState node in surfaces)
            {
                float restored = Mathf.Min(remaining, node.maxHealth - node.currentHealth);
                node.currentHealth += restored;
                remaining -= restored;
                restoredTotal += restored;
                if (stopBleeding)
                    node.bleedingPerSecond = 0f;
                // All aliases must agree before aggregate-healing callbacks or
                // a subsequent GetSnapshot can rebuild the anatomy projection.
                SyncLegacySurfaceNode(state, node.nodeId);
                if (remaining <= 0f)
                    break;
            }
            return restoredTotal;
        }

        // Legacy states without authored anatomy retain their original units.
        foreach (CharacterBodyPartHealthState part in state.parts.OrderBy(part => part.HealthRatio))
        {
            float restored = Mathf.Min(remaining, part.maxHealth - part.currentHealth);
            part.currentHealth += restored;
            remaining -= restored;
            restoredTotal += restored;
            if (stopBleeding)
                part.bleedingPerSecond = 0f;
            if (remaining <= 0f)
                break;
        }
        return restoredTotal;
    }

    public void SyncAnatomySurfaceNodesFromLegacy(CharacterBodyHealthState state)
    {
        if (state?.anatomyNodes == null || state.anatomyNodes.Count == 0)
        {
            return;
        }

        foreach (CharacterBodyPartHealthState legacy in state.parts)
        {
            string nodeId = GetSurfaceNodeId(state.anatomyProfileId, legacy.bodyPart);
            AnatomyNodeHealthState node = FindAnatomyNode(state, nodeId);
            if (node == null || node.missing)
            {
                continue;
            }

            node.currentHealth = node.maxHealth * legacy.HealthRatio;
            node.bleedingPerSecond = legacy.bleedingPerSecond;
        }
    }

    public void SyncLegacySurfaceNode(
        CharacterBodyHealthState state,
        string nodeId)
    {
        AnatomyNodeHealthState node = FindAnatomyNode(state, nodeId);
        if (node == null || state?.parts == null)
        {
            return;
        }

        // A typed surface node can back several compatibility parts. Publish
        // every forward alias so a later legacy-to-anatomy sync cannot restore
        // the node from a stale sibling (for example, a Slime membrane).
        foreach (CharacterBodyPartHealthState legacy in state.parts)
        {
            if (legacy == null
                || !string.Equals(
                    GetSurfaceNodeId(state.anatomyProfileId, legacy.bodyPart),
                    node.nodeId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            legacy.currentHealth = legacy.maxHealth * node.HealthRatio;
            legacy.bleedingPerSecond = node.bleedingPerSecond;
        }
    }

    public void KillForDestroyedVitalNode(
        CharacterActor actor,
        CharacterBodyHealthState state,
        string nodeId,
        CharacterDeathCauseCode deathCause,
        string reasonCode)
    {
        AnatomyProfileDefinition profile = ResolveProfile(state.anatomyProfileId);
        if (!profile.TryGetNode(nodeId, out AnatomyNodeDefinition definition)
            || !definition.Vital)
        {
            return;
        }

        AnatomyNodeHealthState node = FindAnatomyNode(state, nodeId);
        if (node != null && (node.missing || node.currentHealth <= 0f) && !actor.IsDead)
        {
            if (actor.IsOwner
                && deathCause == CharacterDeathCauseCode.AgeConditionOrganFailure)
            {
                state.currentHealth = Mathf.Max(1f, state.currentHealth);
                state.injurySeverity = Mathf.Clamp01(
                    1f - (state.currentHealth / Mathf.Max(1f, state.maxHealth)));
                actor.Stats?.ApplyVitalsProjection(new CharacterVitalsSnapshot(
                    state.maxHealth,
                    state.currentHealth,
                    state.injurySeverity));
                return;
            }

            actor.Die(
                deathCause,
                string.IsNullOrWhiteSpace(reasonCode)
                    ? $"anatomy:vital-function-loss:{definition.NodeId}"
                    : reasonCode);
        }
    }

    public AnatomyNodeHealthState FindAnatomyNode(
        CharacterBodyHealthState state,
        string nodeId)
    {
        if (state?.anatomyNodes == null) return null;
        string required = nodeId?.Trim();
        foreach (AnatomyNodeHealthState node in state.anatomyNodes)
            if (node != null && string.Equals(node.nodeId, required, StringComparison.Ordinal))
                return node;
        return null;
    }

    public string GetSurfaceNodeId(
        string profileId,
        CombatBodyPart bodyPart)
    {
        if (anatomyProfiles.TryGet(profileId, out AnatomyProfileDefinition profile))
        {
            for (int index = 0; index < profile.Nodes.Count; index++)
            {
                AnatomyNodeDefinition node = profile.Nodes[index];
                if (node.MapsToLegacyBodyPart && node.LegacyBodyPart == bodyPart)
                    return node.NodeId;
            }
        }

        // Preserve unmapped compatibility aliases in existing saved profiles.
        if (string.Equals(profileId, "anatomy:slime", StringComparison.Ordinal))
        {
            return bodyPart == CombatBodyPart.Head ? "core" : "membrane";
        }

        if (string.Equals(profileId, "anatomy:quadruped", StringComparison.Ordinal))
        {
            return bodyPart switch
            {
                CombatBodyPart.Head => "head",
                CombatBodyPart.Torso => "torso",
                CombatBodyPart.LeftLeg => "forelegs",
                CombatBodyPart.RightLeg => "hindlegs",
                _ => "torso"
            };
        }

        return bodyPart switch
        {
            CombatBodyPart.Head => "head",
            CombatBodyPart.Torso => "torso",
            CombatBodyPart.LeftArm => "arm:left",
            CombatBodyPart.RightArm => "arm:right",
            CombatBodyPart.LeftLeg => "leg:left",
            CombatBodyPart.RightLeg => "leg:right",
            _ => "torso"
        };
    }

    public AnatomyNodeHealthState CloneAnatomyNode(
        AnatomyNodeHealthState source)
    {
        if (source == null)
        {
            return null;
        }

        return new AnatomyNodeHealthState
        {
            nodeId = source.nodeId ?? string.Empty,
            maxHealth = source.maxHealth,
            currentHealth = source.currentHealth,
            bleedingPerSecond = source.bleedingPerSecond,
            infection = source.infection,
            missing = source.missing,
            installedPartId = source.installedPartId ?? string.Empty,
            installedPartKind = source.installedPartKind,
            installedPartEfficiency = source.installedPartEfficiency,
            rejectionBurden = source.rejectionBurden,
            mutationBurden = source.mutationBurden,
            moduleBonus = source.moduleBonus,
            recoveryPolicy = source.recoveryPolicy
        };
    }

    public PartRecoveryPolicy ResolveRecoveryPolicy(
        SurgicalPartKind partKind)
    {
        return partKind switch
        {
            SurgicalPartKind.NaturalOrgan => PartRecoveryPolicy.Natural,
            SurgicalPartKind.ArcaneGraft => PartRecoveryPolicy.AssistedRegeneration,
            SurgicalPartKind.Prosthetic => PartRecoveryPolicy.MaintenanceOnly,
            SurgicalPartKind.Implant => PartRecoveryPolicy.MaintenanceOnly,
            _ => PartRecoveryPolicy.Natural
        };
    }

    public AnatomyHealthSnapshot EmptyAnatomySnapshot()
    {
        return new AnatomyHealthSnapshot(
            string.Empty,
            Array.Empty<AnatomyNodeHealthState>(),
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f,
            1f);
    }

    public CharacterBodyHealthSnapshot EmptySnapshot()
    {
        return new CharacterBodyHealthSnapshot(
            Array.Empty<CharacterBodyPartHealthState>(),
            0f,
            0f,
            1f,
            1f,
            1f,
            false);
    }
}

/// <summary>
/// The sole mutable authority for a character's vital and anatomical health.
/// Unity components keep display projections only; save restore swaps this aggregate
/// through <see cref="DungeonRuntimeAggregateRootStore"/>.
/// </summary>
internal sealed class CharacterVitalsAggregateState
{
    internal List<CharacterHealingPendingFactData> PendingHealingFacts { get; } = new();
    internal List<CharacterFatalityPendingFactData> PendingFatalityFacts { get; } = new();
    private readonly Dictionary<CharacterId, CharacterBodyHealthState> characters =
        new Dictionary<CharacterId, CharacterBodyHealthState>();

    internal IReadOnlyDictionary<CharacterId, CharacterBodyHealthState> Characters =>
        characters;

    internal bool TryGet(
        CharacterId characterId,
        out CharacterBodyHealthState state)
    {
        return characters.TryGetValue(characterId, out state);
    }

    internal void Set(CharacterId characterId, CharacterBodyHealthState state)
    {
        if (!characterId.IsValid)
        {
            throw new ArgumentException(
                "A valid CharacterId is required for character vitals.",
                nameof(characterId));
        }

        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        state.characterId = characterId.Value;
        characters[characterId] = state;
    }

    internal CharacterVitalsAggregateState Clone(
        CharacterBodyHealthStateRules stateRules)
    {
        if (stateRules == null)
        {
            throw new ArgumentNullException(nameof(stateRules));
        }

        CharacterVitalsAggregateState clone = new CharacterVitalsAggregateState();
        foreach (var fact in PendingHealingFacts) clone.PendingHealingFacts.Add(fact.Clone());
        foreach (var fact in PendingFatalityFacts) clone.PendingFatalityFacts.Add(fact.Clone());
        foreach (KeyValuePair<CharacterId, CharacterBodyHealthState> entry in characters)
        {
            clone.Set(entry.Key, stateRules.CloneState(entry.Value));
        }

        return clone;
    }
}

internal sealed class CharacterVitalsRestoreCandidate :
    CharacterBodyHealthRestoreCandidate
{
    internal CharacterVitalsRestoreCandidate(CharacterVitalsAggregateState state)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
    }

    internal CharacterVitalsAggregateState State { get; }
}

/// <summary>
/// Owns character-vitals aggregate access, legacy projection, and persistence.
/// Combat/anatomy orchestration remains in <see cref="CharacterBodyHealthRuntime"/>.
/// </summary>
internal sealed class CharacterVitalsAuthority
{
    private readonly DungeonRuntimeAggregateRootStore aggregateRootStore;
    private readonly CharacterBodyHealthStateRules stateRules;

    internal CharacterVitalsAuthority(
        DungeonRuntimeAggregateRootStore aggregateRootStore,
        CharacterBodyHealthStateRules stateRules)
    {
        this.aggregateRootStore = aggregateRootStore
            ?? throw new ArgumentNullException(nameof(aggregateRootStore));
        this.stateRules = stateRules
            ?? throw new ArgumentNullException(nameof(stateRules));
    }

    internal int PublishedRestoreRevision =>
        aggregateRootStore.PublishedRestoreRevision;

    internal bool IsRestoreStaging => aggregateRootStore.IsRestoreStaging;

    internal CharacterVitalsAggregateState ReadState =>
        aggregateRootStore.GetOrCreate(() => new CharacterVitalsAggregateState());

    internal CharacterVitalsAggregateState WriteState =>
        aggregateRootStore.GetOrCreateWritable(
            () => new CharacterVitalsAggregateState(),
            source => source.Clone(stateRules));

    internal CharacterVitalsSnapshot GetVitals(CharacterBodyHealthState state) =>
        state == null
            ? DefaultVitals()
            : new CharacterVitalsSnapshot(
                state.maxHealth,
                state.currentHealth,
                state.injurySeverity);

    internal CharacterVitalsSnapshot GetVitals(CharacterId characterId) =>
        characterId.IsValid
        && ReadState.TryGet(characterId, out CharacterBodyHealthState state)
            ? GetVitals(state)
            : DefaultVitals();

    internal void Configure(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float maximumHealth,
        bool resetCurrentHealth)
    {
        float previousMaximum = Mathf.Max(1f, state.maxHealth);
        float nextMaximum = Mathf.Max(1f, maximumHealth);
        state.maxHealth = nextMaximum;
        if (resetCurrentHealth || state.currentHealth <= 0f)
        {
            state.currentHealth = nextMaximum;
        }
        else
        {
            float ratio = state.currentHealth / previousMaximum;
            state.currentHealth = Mathf.Clamp(nextMaximum * ratio, 1f, nextMaximum);
        }

        UpdateInjuryProjection(state);
        Project(actor, state);
    }

    [GameplayInternalOnly(
        "CharacterBodyHealthRuntime is the public command surface for derived maximum-health refresh.",
        "CharacterBodyHealthRuntime")]
    internal void RefreshMaximumHealthPreservingCurrent(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float maximumHealth)
    {
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }
        if (!float.IsFinite(maximumHealth) || maximumHealth <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumHealth),
                maximumHealth,
                "Maximum health must be finite and positive.");
        }

        float nextMaximum = Mathf.Max(1f, maximumHealth);
        state.maxHealth = nextMaximum;
        state.currentHealth = Mathf.Clamp(
            state.currentHealth,
            0f,
            nextMaximum);
        UpdateInjuryProjection(state);
        Project(actor, state);
    }

    internal void RestoreLegacyProjection(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float maximumHealth,
        float currentHealth,
        float injurySeverity)
    {
        state.maxHealth = Mathf.Max(1f, maximumHealth);
        state.currentHealth = Mathf.Clamp(currentHealth, 0f, state.maxHealth);
        // Injury severity is a projection of current/max health. Character-world
        // compatibility input must never become a second mutable authority.
        UpdateInjuryProjection(state);
        Project(actor, state);
    }

    internal void Damage(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float amount,
        CharacterDeathCauseCode deathCause,
        string reasonCode,
        bool allowDeath)
    {
        if (actor == null || state == null || amount <= 0f || state.currentHealth <= 0f)
        {
            return;
        }

        float previousHealth = state.currentHealth;
        state.currentHealth = Mathf.Max(
            allowDeath ? 0f : 1f,
            state.currentHealth - amount);
        if (state.currentHealth < previousHealth)
            state.lastDamageReason = reasonCode?.Trim() ?? string.Empty;
        UpdateInjuryProjection(state);
        Project(actor, state);
        actor.Stats?.NotifyAggregateDamage(
            amount,
            reasonCode,
            allowDeath && state.currentHealth <= 0f,
            deathCause);
    }

    internal void Heal(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float amount)
    {
        if (actor == null || state == null || amount <= 0f || state.currentHealth <= 0f)
        {
            return;
        }

        float before = state.currentHealth;
        state.currentHealth = Mathf.Min(state.maxHealth, state.currentHealth + amount);
        UpdateInjuryProjection(state);
        Project(actor, state);
        float applied = state.currentHealth - before;
        if (applied > 0f)
        {
            actor.Stats?.NotifyAggregateHealing(applied);
        }
    }

    internal void Scale(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float multiplier)
    {
        float safeMultiplier = Mathf.Max(0.01f, multiplier);
        state.maxHealth = Mathf.Max(1f, state.maxHealth * safeMultiplier);
        state.currentHealth = Mathf.Clamp(
            state.currentHealth * safeMultiplier,
            0f,
            state.maxHealth);
        UpdateInjuryProjection(state);
        Project(actor, state);
    }

    internal void SetInjurySeverity(
        CharacterActor actor,
        CharacterBodyHealthState state,
        float injurySeverity)
    {
        state.injurySeverity = Mathf.Clamp01(injurySeverity);
        state.currentHealth = Mathf.Clamp(
            state.maxHealth * (1f - state.injurySeverity),
            1f,
            state.maxHealth);
        Project(actor, state);
        actor.Stats?.NotifyAggregateInjurySeverity(state.injurySeverity);
    }

    internal void Kill(
        CharacterActor actor,
        CharacterBodyHealthState state,
        CharacterDeathCauseCode cause,
        string reasonCode)
    {
        bool alreadyDead = state.currentHealth <= 0f;
        state.currentHealth = 0f;
        state.injurySeverity = 1f;
        Project(actor, state);
        if (!alreadyDead)
        {
            actor.Stats?.NotifyAggregateDeath(cause, reasonCode);
        }
    }

    internal void Project(
        CharacterActor actor,
        CharacterBodyHealthState state)
    {
        actor?.Stats?.ApplyVitalsProjection(GetVitals(state));
    }

    internal DungeonCharacterBodyHealthSaveData Capture()
    {
        return new DungeonCharacterBodyHealthSaveData
        {
            version = DungeonCharacterBodyHealthSaveData.CurrentVersion,
            pendingHealingFacts = ReadState.PendingHealingFacts.Select(value => value.Clone()).ToList(),
            pendingFatalityFacts = ReadState.PendingFatalityFacts.Select(value => value.Clone()).ToList(),
            characters = ReadState.Characters.Values
                .Select(CloneForCapture)
                .OrderBy(state => state.characterId, StringComparer.Ordinal)
                .ToList()
        };
    }

    internal void ValidateRestore(DungeonCharacterBodyHealthSaveData saveData, DungeonGameRestoreReport report)
    {
        if (report == null)
        {
            throw new ArgumentNullException(nameof(report));
        }
        if (saveData == null)
        {
            report.AddError("Character body-health payload is null.");
            return;
        }
        if (saveData.version != DungeonCharacterBodyHealthSaveData.CurrentVersion)
        {
            report.AddError($"Character body-health payload V{saveData.version} is incompatible; "
                + $"expected V{DungeonCharacterBodyHealthSaveData.CurrentVersion}.");
        }
        if (saveData.characters == null)
        {
            report.AddError("Character body-health payload has a null character list.");
            return;
        }

        try { CharacterHealingFact.ValidatePending(saveData.pendingHealingFacts); }
        catch (ArgumentException exception) { report.AddError(exception.Message); }
        try { CharacterFatalityFact.ValidatePending(saveData.pendingFatalityFacts); }
        catch (ArgumentException exception) { report.AddError(exception.Message); }
        HashSet<CharacterId> characterIds = new HashSet<CharacterId>();
        string previousCharacterId = null;
        foreach (CharacterBodyHealthState state in saveData.characters)
        {
            string rawCharacterId = state?.characterId ?? string.Empty;
            CharacterId characterId = new CharacterId(rawCharacterId);
            if (state == null || !characterId.IsValid
                || !string.Equals(characterId.Value, rawCharacterId, StringComparison.Ordinal)
                || !characterIds.Add(characterId) || previousCharacterId != null
                && string.CompareOrdinal(previousCharacterId, rawCharacterId) >= 0)
            {
                report.AddError("Character body-health payload contains a null, non-canonical, "
                    + "duplicate, or unordered CharacterId.");
                continue;
            }
            previousCharacterId = rawCharacterId;
            ValidateCharacterState(state, report);
        }
        if (saveData.pendingHealingFacts != null)
            foreach (var pending in saveData.pendingHealingFacts)
                if (pending?.fact != null && !characterIds.Contains(new CharacterId(pending.fact.characterId)))
                    report.AddError("character-healing-pending-owner-missing");
        if (saveData.pendingFatalityFacts != null)
            foreach (var pending in saveData.pendingFatalityFacts)
                if (pending?.fact != null)
                {
                    var state = saveData.characters.FirstOrDefault(value => value?.characterId == pending.fact.characterId);
                    if (state == null || state.currentHealth != 0f)
                        report.AddError("character-fatality-pending-owner-missing-or-alive");
                    if (saveData.pendingHealingFacts?.Any(value => value?.fact?.characterId == pending.fact.characterId) == true)
                        report.AddError("character-vitals-pending-owner-conflict");
                }
    }

    internal CharacterBodyHealthRestoreCandidate PrepareRestore(
        DungeonCharacterBodyHealthSaveData saveData)
    {
        DungeonGameRestoreReport validation = new DungeonGameRestoreReport();
        ValidateRestore(saveData, validation);
        if (!validation.Success)
        {
            throw new InvalidOperationException(
                "Character body-health restore rejected an invalid V7 candidate: "
                + string.Join(" | ", validation.Errors));
        }

        CharacterVitalsAggregateState restoredAggregate = new CharacterVitalsAggregateState();
        foreach (var fact in saveData.pendingHealingFacts) restoredAggregate.PendingHealingFacts.Add(fact.Clone());
        foreach (var fact in saveData.pendingFatalityFacts) restoredAggregate.PendingFatalityFacts.Add(fact.Clone());
        foreach (CharacterBodyHealthState source in saveData.characters)
        {
            CharacterId characterId = new CharacterId(source.characterId);
            CharacterBodyHealthState restored = stateRules.CloneState(source);
            restoredAggregate.Set(characterId, restored);
        }

        return new CharacterVitalsRestoreCandidate(restoredAggregate);
    }

    internal void PublishRestore(CharacterBodyHealthRestoreCandidate candidate)
    {
        if (candidate is not CharacterVitalsRestoreCandidate prepared)
        {
            throw new InvalidOperationException(
                "Character body-health restore candidate has the wrong owner.");
        }

        aggregateRootStore.Replace(prepared.State);
    }

    private CharacterBodyHealthState CloneForCapture(CharacterBodyHealthState source)
    {
        CharacterBodyHealthState clone = stateRules.CloneState(source);
        clone.parts = clone.parts.OrderBy(part => part.bodyPart).ToList();
        clone.anatomyNodes = clone.anatomyNodes.OrderBy(
            node => node.nodeId, StringComparer.Ordinal).ToList();
        return clone;
    }

    private void ValidateCharacterState(CharacterBodyHealthState state, DungeonGameRestoreReport report)
    {
        if (!IsFiniteInRange(state.maxHealth, 1f, float.MaxValue)
            || !IsFiniteInRange(state.currentHealth, 0f, state.maxHealth)
            || !IsFiniteInRange(state.injurySeverity, 0f, 1f)
            || !IsFiniteInRange(state.bloodLoss, 0f, 100f)
            || !IsFiniteInRange(state.suppression, 0f, 100f)
            || !IsFiniteInRange(state.burningDamagePerSecond, 0f, float.MaxValue)
            || !IsFiniteInRange(state.burningRemainingSeconds, 0f, float.MaxValue)
            || !IsFiniteInRange(state.sedationRatio, 0f, 1f)
            || !IsFiniteInRange(state.sedationRemainingSeconds, 0f, float.MaxValue)
            || !IsFiniteInRange(state.manaBlockedRemainingSeconds, 0f, float.MaxValue)
            || !IsFiniteInRange(state.maxMana, 1f, float.MaxValue)
            || !IsFiniteInRange(state.currentMana, 0f, state.maxMana)
            || state.lastDamageReason == null || !string.Equals(state.lastDamageReason,
                state.lastDamageReason.Trim(), StringComparison.Ordinal))
        {
            report.AddError($"Character body-health '{state.characterId}' has invalid "
                + "vital numeric or reason state.");
        }

        float expectedInjury = 1f - state.currentHealth / state.maxHealth;
        if (!Mathf.Approximately(state.injurySeverity, expectedInjury))
        {
            report.AddError($"Character body-health '{state.characterId}' has an "
                + "inconsistent injury projection.");
        }
        CharacterBodyHealthState downedCandidate = stateRules.CloneState(state);
        stateRules.UpdateDowned(downedCandidate);
        if (downedCandidate.downed != state.downed)
        {
            report.AddError($"Character body-health '{state.characterId}' has an "
                + "inconsistent downed projection.");
        }

        if (!stateRules.TryResolveProfile(state.anatomyProfileId,
                out AnatomyProfileDefinition profile)
            || !string.Equals(profile.ProfileId, state.anatomyProfileId,
                StringComparison.Ordinal))
        {
            report.AddError($"Character body-health '{state.characterId}' references "
                + $"unknown anatomy profile '{state.anatomyProfileId}'.");
            return;
        }

        ValidateParts(state, report);
        ValidateAnatomyNodes(state, profile, report);
    }

    private static void ValidateParts(CharacterBodyHealthState state, DungeonGameRestoreReport report)
    {
        int requiredCount = Enum.GetValues(typeof(CombatBodyPart)).Length;
        if (state.parts == null || state.parts.Count != requiredCount)
        {
            report.AddError($"Character body-health '{state.characterId}' must contain "
                + $"exactly {requiredCount} body parts.");
            return;
        }

        HashSet<CombatBodyPart> bodyParts = new HashSet<CombatBodyPart>();
        int previous = -1;
        foreach (CharacterBodyPartHealthState part in state.parts)
        {
            int value = part == null ? -1 : (int)part.bodyPart;
            if (part == null
                || !Enum.IsDefined(typeof(CombatBodyPart), part.bodyPart)
                || value <= previous
                || !bodyParts.Add(part.bodyPart)
                || !IsFiniteInRange(part.maxHealth, 1f, float.MaxValue)
                || !IsFiniteInRange(part.currentHealth, 0f, part.maxHealth)
                || !IsFiniteInRange(part.bleedingPerSecond, 0f, float.MaxValue))
            {
                report.AddError($"Character body-health '{state.characterId}' has a null, "
                    + "duplicate, unordered, or invalid body part.");
                continue;
            }
            previous = value;
        }
    }

    private static void ValidateAnatomyNodes(CharacterBodyHealthState state,
        AnatomyProfileDefinition profile, DungeonGameRestoreReport report)
    {
        if (state.anatomyNodes == null
            || state.anatomyNodes.Count != profile.Nodes.Count)
        {
            report.AddError($"Character body-health '{state.characterId}' does not contain "
                + "the exact authored anatomy node set.");
            return;
        }

        HashSet<string> nodeIds = new HashSet<string>(StringComparer.Ordinal);
        string previousNodeId = null;
        foreach (AnatomyNodeHealthState node in state.anatomyNodes)
        {
            string nodeId = node?.nodeId ?? string.Empty;
            bool validInstalledId = string.IsNullOrEmpty(node?.installedPartId)
                || node.installedPartId.StartsWith("surgical-part:", StringComparison.Ordinal);
            if (node == null
                || string.IsNullOrWhiteSpace(nodeId)
                || !string.Equals(nodeId, nodeId.Trim(), StringComparison.Ordinal)
                || !profile.TryGetNode(nodeId, out _)
                || !nodeIds.Add(nodeId)
                || previousNodeId != null
                    && string.CompareOrdinal(previousNodeId, nodeId) >= 0
                || !validInstalledId
                || node.installedPartId == null
                || !string.Equals(node.installedPartId, node.installedPartId.Trim(),
                    StringComparison.Ordinal)
                || !Enum.IsDefined(typeof(SurgicalPartKind), node.installedPartKind)
                || !Enum.IsDefined(typeof(PartRecoveryPolicy), node.recoveryPolicy)
                || !IsFiniteInRange(node.maxHealth, 1f, float.MaxValue)
                || !IsFiniteInRange(node.currentHealth, 0f, node.maxHealth)
                || !IsFiniteInRange(node.bleedingPerSecond, 0f, float.MaxValue)
                || !IsFiniteInRange(node.infection, 0f, 100f)
                || !IsFiniteInRange(
                    node.installedPartEfficiency,
                    0f,
                    CharacterAnatomyStateBounds.MaximumInstalledPartEfficiency)
                || !IsFiniteInRange(node.rejectionBurden, 0f, 100f)
                || !IsFiniteInRange(node.mutationBurden, 0f, 100f)
                || !IsFiniteInRange(
                    node.moduleBonus,
                    CharacterAnatomyStateBounds.MinimumModuleBonus,
                    CharacterAnatomyStateBounds.MaximumModuleBonus)
                || node.missing && node.currentHealth > 0f)
            {
                report.AddError($"Character body-health '{state.characterId}' has a null, "
                    + "unknown, duplicate, unordered, or invalid anatomy node.");
                continue;
            }
            previousNodeId = nodeId;
        }
    }

    private static bool IsFiniteInRange(float value, float minimum, float maximum) =>
        !float.IsNaN(value)
        && !float.IsInfinity(value)
        && value >= minimum
        && value <= maximum;

    private static CharacterVitalsSnapshot DefaultVitals() =>
        new CharacterVitalsSnapshot(100f, 100f, 0f);

    private static void UpdateInjuryProjection(CharacterBodyHealthState state)
    {
        state.injurySeverity = Mathf.Clamp01(
            1f - state.currentHealth / Mathf.Max(1f, state.maxHealth));
    }
}

/// <summary>
/// Applies mood, lifecycle, and run effects and publishes neutral notifications of
/// authoritative vital changes without making <see cref="CharacterStats"/> own them.
/// </summary>
internal static class CharacterVitalsSideEffectAdapter
{
    internal static void NotifyDamage(
        CharacterStats owner,
        CharacterActor actor,
        IGameEventBus gameEventBus,
        float amount,
        string reason,
        bool died,
        CharacterDeathCauseCode deathCause)
    {
        CharacterPerformanceSnapshot negativeMoodDuration = owner.EvaluatePerformance(
            CharacterPerformanceFormulaIds.NegativeMoodDuration);
        if (negativeMoodDuration.IsApplicable)
        {
            owner.ApplyMoodFactor(
                "health:injury",
                "몸을 다침",
                -Mathf.Clamp(amount * 0.25f, 2f, 10f),
                180f,
                2);
        }
        gameEventBus.Publish(new CharacterVitalsChangedEvent(
            CharacterPersistentIdentity.Require(actor),
            CharacterVitalTransition.Damaged,
            amount,
            reason,
            died,
            deathCause));

        if (died)
        {
            owner.NotifyAggregateDeath(
                deathCause,
                reason);
        }
    }

    internal static void NotifyHealing(
        CharacterStats owner,
        CharacterActor actor,
        IGameEventBus gameEventBus,
        float amount)
    {
        owner.ApplyMoodFactor(
            "health:relief",
            "치료받아 안도함",
            Mathf.Clamp(amount * 0.15f, 1f, 6f),
            120f,
            1);
        gameEventBus.Publish(new CharacterVitalsChangedEvent(
            CharacterPersistentIdentity.Require(actor),
            CharacterVitalTransition.Healed,
            amount));
    }

    internal static float NotifyInjurySeverity(
        CharacterActor actor,
        IGameEventBus gameEventBus,
        float value)
    {
        float injurySeverity = Mathf.Clamp01(value);
        gameEventBus.Publish(new CharacterVitalsChangedEvent(
            CharacterPersistentIdentity.Require(actor),
            CharacterVitalTransition.InjurySeverityChanged,
            injurySeverity));
        return injurySeverity;
    }

    internal static void NotifyDeath(
        CharacterStats owner,
        CharacterActor actor,
        CharacterIdentity identity,
        CharacterVisual visual,
        CharacterLifecycle lifecycle,
        IGameEventBus gameEventBus,
        ICharacterDeathEventFactory deathEventFactory,
        IOwnerRunLifecycleService ownerRunLifecycleService,
        CharacterDeathCauseCode cause,
        string reasonCode,
        string parentPublicationKey = "")
    {
        if (lifecycle != null
            && lifecycle.CurrentState == CharacterLifecycleState.Despawned)
        {
            return;
        }

        visual?.SetRenderersVisible(true);
        gameEventBus.Publish(new CharacterVitalsChangedEvent(
            CharacterPersistentIdentity.Require(actor),
            CharacterVitalTransition.Died,
            1f,
            reasonCode,
            wasFatal: true,
            deathCause: cause));
        lifecycle?.SetLifecycleState(CharacterLifecycleState.Despawned);

        (gameEventBus
            ?? throw new InvalidOperationException(
                $"{nameof(CharacterBodyHealthStateRules)} requires {nameof(IGameEventBus)} before publishing a death."))
            .Publish((deathEventFactory
                ?? throw new InvalidOperationException(
                    $"{nameof(CharacterBodyHealthStateRules)} requires {nameof(ICharacterDeathEventFactory)} before publishing a death."))
                .Create(
                    actor,
                    cause,
                    parentPublicationKey));

        if (identity != null && identity.IsOwner && actor != null)
        {
            (ownerRunLifecycleService
                ?? throw new InvalidOperationException(
                    $"{nameof(CharacterBodyHealthStateRules)} requires {nameof(IOwnerRunLifecycleService)} for owner death handling."))
                .HandleOwnerDeath(actor, reasonCode);
        }
    }
}
