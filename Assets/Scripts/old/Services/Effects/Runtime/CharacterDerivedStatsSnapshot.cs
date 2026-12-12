using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Unity.Profiling;
using UnityEngine;

public interface ICharacterTransientGameplayEffectSourceQuery
{
    IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor);
    IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(CharacterActor actor);
}

public interface ICharacterEquipmentGameplayEffectSourceQuery
{
    IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(CharacterActor actor);
}

public interface ICharacterSurgicalPartGameplayEffectSourceQuery
{
    IReadOnlyList<IGameplayEffectSource> GetInstalledPartSources(
        CharacterActor actor);
}

public static class CharacterIncrementalGameplayEffectAuthority
{
    public const string Schema =
        "character-incremental-gameplay-effect-authority@1";
    public const float EmbeddedNeutralThreshold = 0.0001f;

    public static float Resolve(float complete, float embedded)
    {
        if (float.IsNaN(complete)
            || float.IsInfinity(complete)
            || float.IsNaN(embedded)
            || float.IsInfinity(embedded))
        {
            throw new InvalidOperationException(
                "Incremental gameplay-effect projection must be finite.");
        }
        float result = Mathf.Abs(embedded) <= EmbeddedNeutralThreshold
            ? complete
            : complete / embedded;
        if (float.IsNaN(result) || float.IsInfinity(result))
            throw new InvalidOperationException(
                "Incremental gameplay-effect multiplier is not finite.");
        return result;
    }

    public static double ResolveAbsoluteMaximum(double completeAbsoluteMaximum)
    {
        if (double.IsNaN(completeAbsoluteMaximum)
            || double.IsInfinity(completeAbsoluteMaximum)
            || completeAbsoluteMaximum < 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(completeAbsoluteMaximum));
        }
        return Math.Max(
            completeAbsoluteMaximum,
            completeAbsoluteMaximum / EmbeddedNeutralThreshold);
    }
}

public sealed class CharacterEquipmentGameplayEffectSourceQuery :
    ICharacterEquipmentGameplayEffectSourceQuery
{
    private sealed class EquipmentEffectSource : IGameplayEffectSource
    {
        public EquipmentEffectSource(
            GameplayEffectSourceKind kind,
            string sourceId,
            IReadOnlyList<GameplayEffectBinding> effects)
        {
            SourceRef = new GameplayEffectSourceRef(kind, sourceId);
            Effects = effects ?? Array.Empty<GameplayEffectBinding>();
        }

        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }

    private readonly ICombatEquipmentRuntime equipment;

    public CharacterEquipmentGameplayEffectSourceQuery(
        ICombatEquipmentRuntime equipment) => this.equipment = equipment
        ?? throw new ArgumentNullException(nameof(equipment));

    public IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(
        CharacterActor actor)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        string characterId = actor.Identity?.PersistentId?.Trim() ?? string.Empty;
        CharacterCombatLoadoutProfile profile = characterId.Length > 0
            && equipment.TryGetActiveProfileSnapshot(
                characterId,
                out CharacterCombatLoadoutProfile equippedProfile)
            ? equippedProfile
            : null;
        if (profile == null
            || ((profile.weaponInstanceIds?.Count ?? 0) == 0
                && (profile.armorInstanceIds?.Count ?? 0) == 0
                && string.IsNullOrWhiteSpace(profile.shieldInstanceId)))
            return Array.Empty<IGameplayEffectSource>();
        List<IGameplayEffectSource> sources = new();
        string[] equippedIds = (profile?.weaponInstanceIds
                ?? new List<string>())
            .Concat(profile?.armorInstanceIds ?? new List<string>())
            .Append(profile?.shieldInstanceId)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        HashSet<string> equippedSet = new(equippedIds, StringComparer.Ordinal);
        foreach (string instanceId in equippedIds)
        {
            if (!equipment.TryGetInstance(
                    instanceId,
                    out CombatEquipmentInstance instance)
                || instance.durabilityRatio <= 0f
                || !equipment.TryGetDefinition(
                    instance.definitionId,
                    out CombatEquipmentDefinitionSO definition))
            {
                equippedSet.Remove(instanceId);
                continue;
            }
            sources.Add(new EquipmentEffectSource(
                GameplayEffectSourceKind.Equipment,
                instance.instanceId,
                definition.Effects));
        }
        foreach (EquipmentModuleInstance module in equipment.ModuleInstances
                     .Where(value => value != null
                         && equippedSet.Contains(value.attachedEquipmentInstanceId))
                     .OrderBy(value => value.instanceId, StringComparer.Ordinal))
        {
            if (equipment.TryGetModuleDefinition(
                    module.definitionId,
                    out EquipmentModuleDefinitionSO definition))
            {
                sources.Add(new EquipmentEffectSource(
                    GameplayEffectSourceKind.EquipmentModule,
                    module.instanceId,
                    definition.Effects));
            }
        }
        return sources;
    }
}

public sealed class CharacterSurgicalPartGameplayEffectSourceQuery :
    ICharacterSurgicalPartGameplayEffectSourceQuery
{
    private sealed class InstalledPartEffectSource : IGameplayEffectSource
    {
        public InstalledPartEffectSource(
            string partInstanceId,
            IReadOnlyList<GameplayEffectBinding> effects)
        {
            SourceRef = new GameplayEffectSourceRef(
                GameplayEffectSourceKind.SurgicalPart,
                partInstanceId);
            Effects = effects ?? Array.Empty<GameplayEffectBinding>();
        }

        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }

    private readonly Func<ISurgicalPartRuntime> partRuntime;
    private readonly IItemDefinitionCatalog items;
    private readonly IAnatomyHealthRuntime anatomy;
    private readonly IAnatomyProfileCatalog anatomyProfiles;
    private readonly ISurgeryOrderDemandQuery surgeryOrders;
    private readonly SurgicalGraftEffectCatalog graftEffects;

    public CharacterSurgicalPartGameplayEffectSourceQuery(
        Func<ISurgicalPartRuntime> partRuntime,
        IItemDefinitionCatalog items,
        IAnatomyHealthRuntime anatomy,
        IAnatomyProfileCatalog anatomyProfiles,
        ISurgeryOrderDemandQuery surgeryOrders,
        SurgicalGraftEffectCatalog graftEffects)
    {
        this.partRuntime = partRuntime
            ?? throw new ArgumentNullException(nameof(partRuntime));
        this.items = items ?? throw new ArgumentNullException(nameof(items));
        this.anatomy = anatomy ?? throw new ArgumentNullException(nameof(anatomy));
        this.anatomyProfiles = anatomyProfiles
            ?? throw new ArgumentNullException(nameof(anatomyProfiles));
        this.graftEffects = graftEffects ?? throw new ArgumentNullException(nameof(graftEffects));
        this.surgeryOrders = surgeryOrders
            ?? throw new ArgumentNullException(nameof(surgeryOrders));
    }

    public IReadOnlyList<IGameplayEffectSource> GetInstalledPartSources(
        CharacterActor actor)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        string characterId = actor.Identity?.PersistentId?.Trim()
            ?? string.Empty;
        if (characterId.Length == 0)
            return Array.Empty<IGameplayEffectSource>();

        ISurgicalPartRuntime parts = partRuntime()
            ?? throw new InvalidOperationException(
                "Installed surgical-part effect projection requires the surgical part runtime.");

        string profileId;
        AnatomyNodeHealthState[] installedNodes;
        if (anatomy is ICharacterInstalledPartAnatomyQuery installedQuery)
        {
            (profileId, installedNodes) = installedQuery.GetInstalledPartNodes(actor);
            if (installedNodes == null)
                throw new InvalidOperationException(
                    $"Installed surgical-part projection has no anatomy nodes for '{characterId}'.");
        }
        else
        {
            AnatomyHealthSnapshot snapshot = anatomy.GetAnatomySnapshot(actor);
            profileId = snapshot.ProfileId;
            IReadOnlyList<AnatomyNodeHealthState> snapshotNodes = snapshot.Nodes
                ?? throw new InvalidOperationException(
                    $"Installed surgical-part projection has no anatomy nodes for '{characterId}'.");
            installedNodes = snapshotNodes.Where(value => value != null
                && !string.IsNullOrWhiteSpace(value.installedPartId)).ToArray();
        }
        IReadOnlyList<SurgicalPartInstance> runtimeParts = parts.Parts
            ?? throw new InvalidOperationException(
                "Installed surgical-part effect projection requires the surgical part collection.");
        if (installedNodes.Length == 0 && runtimeParts.Count == 0)
            return Array.Empty<IGameplayEffectSource>();
        SurgicalPartInstance[] installedParts = runtimeParts.Where(value =>
                value != null
                && value.installed
                && string.Equals(
                    value.installedSubjectId,
                    characterId,
                    StringComparison.Ordinal))
            .ToArray();
        if (installedNodes.Length == 0)
        {
            if (installedParts.Length != 0)
            {
                throw new InvalidOperationException(
                    $"Installed surgical part '{installedParts[0].partInstanceId}' has no unique anatomy forward reference for '{characterId}'.");
            }
            return Array.Empty<IGameplayEffectSource>();
        }
        if (!anatomyProfiles.TryGet(
                profileId,
                out AnatomyProfileDefinition profile))
        {
            throw new InvalidOperationException(
                $"Installed surgical-part projection references unknown anatomy profile "
                + $"'{profileId}' for '{characterId}'.");
        }
        IReadOnlyList<SurgeryOrder> activeOrders = surgeryOrders.ActiveOrders
            ?? throw new InvalidOperationException(
                "Installed surgical-part projection requires the active surgery-order collection.");

        if (installedNodes.GroupBy(
                node => node.installedPartId,
                StringComparer.Ordinal)
            .Any(group => group.Count() != 1))
        {
            throw new InvalidOperationException(
                $"Installed surgical-part ownership has duplicate anatomy forward references for '{characterId}'.");
        }

        List<IGameplayEffectSource> sources = new();
        foreach (AnatomyNodeHealthState node in installedNodes
                     .OrderBy(value => value.nodeId, StringComparer.Ordinal))
        {
            SurgicalPartInstance[] matchingParts = runtimeParts
                .Where(value => value != null
                    && string.Equals(
                        value.partInstanceId,
                        node.installedPartId,
                        StringComparison.Ordinal))
                .ToArray();
            if (matchingParts.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Installed surgical-part ownership has a missing or duplicate surgery owner "
                    + $"for '{characterId}:{node.nodeId}'.");
            }

            SurgicalPartInstance part = matchingParts[0];
            bool hasBodyCommittedIncomingOrder =
                HasBodyCommittedIncomingOrder(
                    activeOrders,
                    characterId,
                    node,
                    part);
            bool bodyCommittedIncoming = hasBodyCommittedIncomingOrder
                && IsBodyCommittedReplacementIncoming(
                    activeOrders,
                    runtimeParts,
                    installedNodes,
                    characterId,
                    node,
                    part);
            bool ownershipDrifted =
                (!part.installed && !bodyCommittedIncoming)
                || hasBodyCommittedIncomingOrder && !bodyCommittedIncoming
                || part.installed
                    && !string.Equals(
                        part.installedSubjectId,
                        characterId,
                        StringComparison.Ordinal)
                || part.kind != node.installedPartKind
                || !SurgicalPartAnatomyCompatibility.IsCompatible(
                    profile,
                    part.nodeId,
                    node.nodeId);
            if (ownershipDrifted)
            {
                throw new InvalidOperationException(
                    $"Installed surgical-part ownership drifted for '{characterId}:{node.nodeId}'.");
            }
            if (!part.installed)
                continue;

            var bindings = new List<GameplayEffectBinding>();
            int compatibleSlotCount = profile.Nodes.Count(candidate =>
                candidate != null && SurgicalPartAnatomyCompatibility.IsCompatible(
                    profile, part.nodeId, candidate.NodeId));
            if (compatibleSlotCount <= 0)
                throw new InvalidOperationException(
                    $"Installed surgical part '{part.partInstanceId}' has no authored compatible anatomy slot.");
            float strength = Mathf.Clamp(node.ConditionFactor
                * Mathf.Max(0f, node.installedPartEfficiency), 0f,
                CharacterAnatomyStateBounds.MaximumInstalledPartEfficiency);
            string itemId = part.itemDefinitionId?.Trim() ?? string.Empty;
            if (itemId.Length > 0)
            {
                if (!items.TryGet(new ItemDefinitionId(itemId), out ItemDefinitionSO item))
                    throw new InvalidOperationException(
                        $"Installed surgical part '{part.partInstanceId}' references unknown item '{itemId}'.");
                if (item.TryGetFeature(out InstalledSurgicalPartEffectItemFeature feature))
                    bindings.AddRange((feature.effects ?? new List<GameplayEffectBinding>())
                        .Where(value => value?.definition != null)
                        .Select(value => Scale(value, strength, compatibleSlotCount)));
            }
            if (!string.IsNullOrWhiteSpace(part.specialEffectId))
            {
                var graft = graftEffects.Require(part.specialEffectId);
                float specialStrength = Mathf.Clamp01(strength * part.specialEffectStrength);
                bindings.AddRange(graft.Effects.Select(value =>
                    Scale(value, specialStrength, compatibleSlotCount)));
            }
            if (bindings.Count > 0)
                sources.Add(new InstalledPartEffectSource(part.partInstanceId, bindings));
        }

        foreach (SurgicalPartInstance part in installedParts)
        {
            int forwardReferenceCount = installedNodes.Count(node => string.Equals(
                node.installedPartId,
                part.partInstanceId,
                StringComparison.Ordinal));
            if (forwardReferenceCount == 1)
                continue;
            if (forwardReferenceCount == 0
                && IsBodyCommittedReplacementOld(
                    activeOrders,
                    runtimeParts,
                    installedNodes,
                    characterId,
                    part))
            {
                continue;
            }
            if (forwardReferenceCount != 1)
            {
                throw new InvalidOperationException(
                    $"Installed surgical part '{part.partInstanceId}' has no unique anatomy forward reference for '{characterId}'.");
            }
        }

        return sources;
    }

    private static bool HasBodyCommittedIncomingOrder(
        IReadOnlyList<SurgeryOrder> activeOrders,
        string characterId,
        AnatomyNodeHealthState node,
        SurgicalPartInstance incoming)
    {
        return activeOrders.Any(order => order != null
            && order.replacementPhase ==
                SurgicalPartReplacementPhase.BodyCommitted
            && string.Equals(
                order.subject?.subjectId,
                characterId,
                StringComparison.Ordinal)
            && string.Equals(
                order.targetNodeId,
                node.nodeId,
                StringComparison.Ordinal)
            && string.Equals(
                order.replacementIncomingPartId,
                incoming.partInstanceId,
                StringComparison.Ordinal));
    }

    private static bool IsBodyCommittedReplacementIncoming(
        IReadOnlyList<SurgeryOrder> activeOrders,
        IReadOnlyList<SurgicalPartInstance> runtimeParts,
        IReadOnlyList<AnatomyNodeHealthState> installedNodes,
        string characterId,
        AnatomyNodeHealthState node,
        SurgicalPartInstance incoming)
    {
        SurgeryOrder[] matches = activeOrders.Where(order => order != null
                && order.replacementPhase ==
                    SurgicalPartReplacementPhase.BodyCommitted
                && string.Equals(
                    order.subject?.subjectId,
                    characterId,
                    StringComparison.Ordinal)
                && string.Equals(
                    order.targetNodeId,
                    node.nodeId,
                    StringComparison.Ordinal)
                && string.Equals(
                    order.replacementIncomingPartId,
                    incoming.partInstanceId,
                    StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1
            || string.IsNullOrWhiteSpace(
                matches[0].replacementExpectedOldPartId))
        {
            return false;
        }

        SurgicalPartInstance[] previous = runtimeParts.Where(part => part != null
                && string.Equals(
                    part.partInstanceId,
                    matches[0].replacementExpectedOldPartId,
                    StringComparison.Ordinal))
            .ToArray();
        return previous.Length == 1
            && previous[0].installed
            && string.Equals(
                previous[0].installedSubjectId,
                characterId,
                StringComparison.Ordinal)
            && !string.Equals(
                previous[0].partInstanceId,
                incoming.partInstanceId,
                StringComparison.Ordinal)
            && installedNodes.Count(nodeState => string.Equals(
                nodeState.installedPartId,
                previous[0].partInstanceId,
                StringComparison.Ordinal)) == 0;
    }

    private static bool IsBodyCommittedReplacementOld(
        IReadOnlyList<SurgeryOrder> activeOrders,
        IReadOnlyList<SurgicalPartInstance> runtimeParts,
        IReadOnlyList<AnatomyNodeHealthState> installedNodes,
        string characterId,
        SurgicalPartInstance previous)
    {
        SurgeryOrder[] matches = activeOrders.Where(order => order != null
                && order.replacementPhase ==
                    SurgicalPartReplacementPhase.BodyCommitted
                && string.Equals(
                    order.subject?.subjectId,
                    characterId,
                    StringComparison.Ordinal)
                && string.Equals(
                    order.replacementExpectedOldPartId,
                    previous.partInstanceId,
                    StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1
            || string.IsNullOrWhiteSpace(matches[0].replacementIncomingPartId)
            || string.Equals(
                matches[0].replacementIncomingPartId,
                previous.partInstanceId,
                StringComparison.Ordinal))
        {
            return false;
        }

        SurgicalPartInstance[] incoming = runtimeParts.Where(part => part != null
                && string.Equals(
                    part.partInstanceId,
                    matches[0].replacementIncomingPartId,
                    StringComparison.Ordinal))
            .ToArray();
        return incoming.Length == 1
            && installedNodes.Count(node => string.Equals(
                node.nodeId,
                matches[0].targetNodeId,
                StringComparison.Ordinal)
                && string.Equals(
                    node.installedPartId,
                    incoming[0].partInstanceId,
                    StringComparison.Ordinal)) == 1;
    }

    private static GameplayEffectBinding Scale(
        GameplayEffectBinding source,
        float strength,
        int compatibleSlotCount)
    {
        if (compatibleSlotCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(compatibleSlotCount));

        float scaledValue = source.definition.Operation switch
        {
            GameplayEffectOperation.Multiply =>
                1f + (source.value - 1f) * strength,
            GameplayEffectOperation.AddFlat or GameplayEffectOperation.AddPercent =>
                source.value * strength,
            _ => throw new InvalidOperationException(
                $"Installed surgical-part effect '{source.bindingId}' uses unsupported operation "
                + source.definition.Operation)
        };
        float value = scaledValue;
        if (compatibleSlotCount > 1)
        {
            if (source.definition.Operation == GameplayEffectOperation.Multiply)
            {
                if (float.IsNaN(scaledValue)
                    || float.IsInfinity(scaledValue)
                    || scaledValue <= 0f)
                {
                    throw new InvalidOperationException(
                        $"Installed surgical-part effect '{source.bindingId}' cannot allocate nonpositive or non-finite multiplier '{scaledValue}' across {compatibleSlotCount} compatible slots.");
                }
                value = Mathf.Pow(scaledValue, 1f / compatibleSlotCount);
            }
            else
            {
                value = scaledValue / compatibleSlotCount;
            }
        }
        return new GameplayEffectBinding
        {
            bindingId = source.bindingId,
            definition = source.definition,
            value = value,
            condition = source.condition
        };
    }
}

public sealed class CharacterTransientGameplayEffectSourceQuery :
    ICharacterTransientGameplayEffectSourceQuery
{
    private readonly IGameContentDefinitionSource content;
    private readonly IBlueprintResearchStateService research;
    private readonly ICharacterCombatSpecialStatusQuery combatStatuses;

    public CharacterTransientGameplayEffectSourceQuery(
        IGameContentDefinitionSource content,
        IBlueprintResearchStateService research,
        ICharacterCombatSpecialStatusQuery combatStatuses)
    {
        this.content = content ?? throw new ArgumentNullException(nameof(content));
        this.research = research ?? throw new ArgumentNullException(nameof(research));
        this.combatStatuses = combatStatuses
            ?? throw new ArgumentNullException(nameof(combatStatuses));
    }

    public IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor)
    {
        CharacterId characterId = new(actor?.Identity?.PersistentId);
        if (!characterId.IsValid)
            return Array.Empty<IGameplayEffectSource>();
        CharacterCombatSpecialStatusSnapshot status =
            combatStatuses.GetCombatSpecialStatus(characterId);
        if (status.SedationRemainingSeconds <= 0f
            || status.SedationRatio <= 0f)
            return Array.Empty<IGameplayEffectSource>();

        float activityMultiplier = 1f
            - Mathf.Clamp(status.SedationRatio, 0f, 0.8f);
        string[] targets =
        {
            GameplayEffectTargetIds.MoveSpeed,
            GameplayEffectTargetIds.WorkSpeed,
            GameplayEffectTargetIds.CombatPower
        };
        List<GameplayEffectBinding> bindings = new();
        foreach (string target in targets)
        {
            GameplayEffectDefinitionSO definition = content
                .GetAll<GameplayEffectDefinitionSO>()
                .FirstOrDefault(value => value != null
                    && string.Equals(
                        value.TargetId,
                        target,
                        StringComparison.Ordinal));
            if (definition == null)
                throw new InvalidOperationException(
                    $"Sedation status requires gameplay effect target '{target}'.");
            bindings.Add(new GameplayEffectBinding
            {
                bindingId = $"status:sedation:{target}",
                definition = definition,
                value = activityMultiplier
            });
        }
        return new IGameplayEffectSource[]
        {
            new RuntimeStatusEffectSource(
                $"status:sedation:{characterId.Value}",
                bindings)
        };
    }

    public IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(
        CharacterActor actor)
    {
        IReadOnlyList<ResearchProjectSO> projects = content.GetAll<ResearchProjectSO>();
        BlueprintResearchState state = null;
        List<ResearchProjectSO> completed = null;
        for (int index = 0; index < projects.Count; index++)
        {
            ResearchProjectSO project = projects[index];
            if (project == null || project.Effects.Count == 0 || !project.ProjectId.IsValid)
                continue;
            state ??= research.GetState();
            if (state.Projects.IsCompleted(project.ProjectId))
                (completed ??= new List<ResearchProjectSO>()).Add(project);
        }
        return completed == null ? Array.Empty<IGameplayEffectSource>()
            : completed.OrderBy(value => value.ProjectId.Value, StringComparer.Ordinal)
                .Cast<IGameplayEffectSource>().ToArray();
    }

    private sealed class RuntimeStatusEffectSource : IGameplayEffectSource
    {
        public RuntimeStatusEffectSource(
            string sourceId,
            IReadOnlyList<GameplayEffectBinding> effects)
        {
            SourceRef = new GameplayEffectSourceRef(
                GameplayEffectSourceKind.Status,
                sourceId);
            Effects = effects ?? Array.Empty<GameplayEffectBinding>();
        }

        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }
}

public sealed class CharacterDerivedStatsSnapshot
{
    private readonly GameplayEffectContribution[] contributions;

    public CharacterDerivedStatsSnapshot(
        string revisionKey,
        IReadOnlyDictionary<string, float> values,
        IReadOnlyList<GameplayEffectContribution> contributions)
    {
        RevisionKey = revisionKey ?? string.Empty;
        if (values == null) throw new ArgumentNullException(nameof(values));
        if (contributions == null) throw new ArgumentNullException(nameof(contributions));
        Values = new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(
            values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        this.contributions = contributions.Select(CopyContribution).ToArray();
    }

    public string RevisionKey { get; }
    public IReadOnlyDictionary<string, float> Values { get; }
    public IReadOnlyList<GameplayEffectContribution> Contributions =>
        Array.AsReadOnly(contributions.Select(CopyContribution).ToArray());
    public float Get(string targetId, float fallback = 1f) =>
        Values.TryGetValue(targetId?.Trim() ?? string.Empty, out float value)
            ? value
            : fallback;

    private static GameplayEffectContribution CopyContribution(GameplayEffectContribution value) =>
        value == null ? null : new GameplayEffectContribution
        {
            EffectId = value.EffectId,
            Source = value.Source,
            BindingId = value.BindingId,
            AuthoredValue = value.AuthoredValue,
            AppliedValue = value.AppliedValue,
            Suppressed = value.Suppressed,
            SuppressionReason = value.SuppressionReason,
            Definition = value.Definition
        };
}

public sealed class CharacterDerivedStatsSnapshotProjector
{
    private const int MaximumCachedSnapshots = 512;
    private const int MaximumRetainedKeyCapacity = 8192;
    private const int MaximumBuilderLookupLength = 8192;
    private System.Text.StringBuilder revisionKeyBuffer;
    private static readonly ProfilerMarker CollectSourcesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.CollectSources");
    private static readonly ProfilerMarker NumericValueMarker = new("CharacterEffects.Numeric.Value");
    private static readonly ProfilerMarker RevisionKeyMarker = new(ProfilerCategory.Scripts, "CharacterEffects.BuildRevisionKey");
    private static readonly ProfilerMarker KeyIdentityMarker = new("CharacterEffects.RevisionKey.Identity");
    private static readonly ProfilerMarker KeySourceHeaderMarker = new("CharacterEffects.RevisionKey.SourceHeader");
    private static readonly ProfilerMarker KeyBindingSegmentMarker = new("CharacterEffects.RevisionKey.BindingSegment");
    private static readonly ProfilerMarker KeyContextSegmentMarker = new("CharacterEffects.RevisionKey.ContextSegment");
    private static readonly ProfilerMarker KeyBaseValuesSegmentMarker = new("CharacterEffects.RevisionKey.BaseValuesSegment");
    private static readonly ProfilerMarker KeyFinalTextMarker = new("CharacterEffects.RevisionKey.FinalText");
    private static readonly ProfilerMarker CacheProjectMarker = new("CharacterEffects.Cache.ProjectCaptured");
    private static readonly ProfilerMarker CacheLookupMarker = new("CharacterEffects.Cache.Lookup");
    private static readonly ProfilerMarker CacheHitMarker = new("CharacterEffects.Cache.Hit");
    private static readonly ProfilerMarker CacheMissMarker = new("CharacterEffects.Cache.Miss");
    private static readonly ProfilerMarker CacheClearMarker = new("CharacterEffects.Cache.Clear");
    private static readonly ProfilerMarker SelectedTraitsMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SelectedTraits");
    private static readonly ProfilerMarker AcquiredCaptureMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredCapture");
    private static readonly ProfilerMarker AcquiredSettingsMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredSettings");
    private static readonly ProfilerMarker AcquiredModulesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredModules");
    private static readonly ProfilerMarker AcquiredProjectMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredProject");
    private static readonly ProfilerMarker SkillDrawbackMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SkillDrawbacks");
    private static readonly ProfilerMarker SpeciesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Species");
    private static readonly ProfilerMarker EquipmentMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Equipment");
    private static readonly ProfilerMarker SurgicalMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SurgicalParts");
    private static readonly ProfilerMarker StatusMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Status");
    private static readonly ProfilerMarker ResearchMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Research");
    private static readonly ProfilerMarker SourceSortMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Sort");

    private readonly IGameContentDefinitionSource content;
    private readonly ICharacterEquipmentGameplayEffectSourceQuery equipment;
    private readonly ICharacterTransientGameplayEffectSourceQuery transient;
    private readonly ICharacterSurgicalPartGameplayEffectSourceQuery surgicalParts;
    private readonly ExtremeTraitRuntime extremeTraits;
    private readonly IGameClock gameClock;
    // Stored keys are strings. Only a synchronous lookup may borrow the leased builder.
    private readonly Dictionary<object, CharacterDerivedStatsSnapshot> cache =
        new(RevisionKeyComparer.Instance);

    public CharacterDerivedStatsSnapshotProjector(
        IGameContentDefinitionSource content,
        ICharacterEquipmentGameplayEffectSourceQuery equipment,
        ICharacterTransientGameplayEffectSourceQuery transient,
        ExtremeTraitRuntime extremeTraits,
        IGameClock gameClock,
        ICharacterSurgicalPartGameplayEffectSourceQuery surgicalParts = null)
    {
        this.content = content ?? throw new ArgumentNullException(nameof(content));
        this.equipment = equipment ?? throw new ArgumentNullException(nameof(equipment));
        this.transient = transient ?? throw new ArgumentNullException(nameof(transient));
        this.extremeTraits = extremeTraits
            ?? throw new ArgumentNullException(nameof(extremeTraits));
        this.gameClock = gameClock ?? throw new ArgumentNullException(nameof(gameClock));
        this.surgicalParts = surgicalParts
            ?? NeutralCharacterSurgicalPartGameplayEffectSourceQuery.Instance;
    }

    public CharacterDerivedStatsSnapshot Project(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
        IGameplayEffectSource[] sources = CollectSourcesArray(actor);
        return ProjectCaptured(actor, baseValues, context, sources);
    }

    private CharacterDerivedStatsSnapshot ProjectCaptured(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        IGameplayEffectSource[] sources)
        => ProjectCapturedCore(actor, baseValues, context, sources, null);

    private CharacterDerivedStatsSnapshot ProjectCapturedCore(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        IGameplayEffectSource[] sources,
        GameplayEffectBindingOrderRead bindingOrder)
    {
        using var projectObservation = CacheProjectMarker.Auto();
        GameplayEffectContext effectiveContext = (context ?? new GameplayEffectContext())
            .WithConditions(extremeTraits.GetActiveConditionIds(actor, gameClock.Time));
        string revision = WriteRevisionKey(
            actor,
            sources,
            baseValues,
            effectiveContext,
            true,
            bindingOrder,
            out CharacterDerivedStatsSnapshot cached);
        if (cached != null)
            using (CacheHitMarker.Auto())
                return cached;

        using var missObservation = CacheMissMarker.Auto();
        Dictionary<string, float> values = new(StringComparer.Ordinal);
        List<GameplayEffectContribution> trace = new();
        foreach (KeyValuePair<string, float> target in baseValues
                     .OrderBy(value => value.Key, StringComparer.Ordinal))
        {
            GameplayEffectProjectionResult projection =
                CharacterGameplayEffectProjector.Resolve(
                    target.Key,
                    target.Value,
                    sources,
                    effectiveContext);
            values.Add(target.Key, projection.Value);
            trace.AddRange(projection.Contributions);
        }
        CharacterDerivedStatsSnapshot snapshot = new(revision, values, trace);
        if (cache.Count >= MaximumCachedSnapshots)
            using (CacheClearMarker.Auto())
                cache.Clear();
        cache.Add(revision, snapshot);
        return snapshot;
    }

    // 한 번의 동기 조회만 소유한다. 전역 상태나 다음 호출에 입력을 남기지 않는다.
    internal ReadProjection CreateReadProjection(CharacterActor actor) => new(this, actor);

    internal sealed class ReadProjection
    {
        private readonly CharacterDerivedStatsSnapshotProjector owner;
        private readonly CharacterActor actor;
        private IGameplayEffectSource[] sources;
        private GameplayEffectBindingOrderRead bindingOrder;
        private bool projected;
        private GameplayEffectContext defaultNumericContext;

        internal ReadProjection(CharacterDerivedStatsSnapshotProjector owner, CharacterActor actor)
        { this.owner = owner; this.actor = actor ?? throw new ArgumentNullException(nameof(actor)); }

        internal bool IsForActor(CharacterActor candidate) => ReferenceEquals(actor, candidate);
        internal bool IsOwnedBy(CharacterDerivedStatsSnapshotProjector candidate) => ReferenceEquals(owner, candidate);

        internal CharacterDerivedStatsSnapshot Project(
            IReadOnlyDictionary<string, float> baseValues, GameplayEffectContext context = null)
        {
            if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
            sources ??= owner.CollectSourcesArray(actor);
            CharacterDerivedStatsSnapshot snapshot = owner.ProjectCapturedCore(actor, baseValues, context, sources,
                projected && sources.Length > 0
                    ? bindingOrder ??= new GameplayEffectBindingOrderRead(sources.Length)
                    : null);
            projected = true;
            return snapshot;
        }

        internal GameplayEffectProjectionResult ProjectValue(
            string targetId, float baseValue, GameplayEffectContext context = null)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
            if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
                throw new ArgumentOutOfRangeException(nameof(baseValue));
            string target = targetId.Trim();
            var snapshot = Project(new Dictionary<string, float>(StringComparer.Ordinal)
                { [target] = baseValue }, context);
            return new GameplayEffectProjectionResult(snapshot.Get(target, baseValue), snapshot.Contributions);
        }

        internal float ProjectNumericValue(string targetId, float baseValue,
            GameplayEffectContext context = null)
        {
            using var measurement = NumericValueMarker.Auto();
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
            if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
                throw new ArgumentOutOfRangeException(nameof(baseValue));
            sources ??= owner.CollectSourcesArray(actor);
            return CharacterGameplayEffectProjector.ResolveValue(
                targetId.Trim(), baseValue, sources, NumericContext(context));
        }

        internal float ProjectNumericValueWithContextFactory(string targetId, float baseValue,
            Func<GameplayEffectContext> contextFactory)
        {
            using var measurement = NumericValueMarker.Auto();
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
            if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
                throw new ArgumentOutOfRangeException(nameof(baseValue));
            if (contextFactory == null) throw new ArgumentNullException(nameof(contextFactory));
            sources ??= owner.CollectSourcesArray(actor);
            return CharacterGameplayEffectProjector.ResolveValueWithContextFactory(
                targetId.Trim(), baseValue, sources, () => NumericContext(contextFactory()));
        }

        internal Dictionary<string, float> ProjectNumericValues(
            IReadOnlyDictionary<string, float> baseValues, GameplayEffectContext context = null)
        {
            if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
            sources ??= owner.CollectSourcesArray(actor);
            return CharacterGameplayEffectProjector.ResolveValues(baseValues, sources, NumericContext(context));
        }

        private GameplayEffectContext NumericContext(GameplayEffectContext context)
        {
            if (context == null && defaultNumericContext != null) return defaultNumericContext;
            var conditions = owner.extremeTraits.GetActiveConditionIds(actor, owner.gameClock.Time);
            // This read already owns a synchronous source snapshot. Its default
            // conditions share that lifetime; explicit contexts remain per call.
            if (context == null) return defaultNumericContext = new GameplayEffectContext(conditions);
            return conditions.Count == 0 ? context : context.WithConditions(conditions);
        }
    }

    public IReadOnlyList<IGameplayEffectSource> CollectSources(CharacterActor actor)
        => CollectSourcesArray(actor);

    private IGameplayEffectSource[] CollectSourcesArray(CharacterActor actor)
    {
        using var sourceObservation = CollectSourcesMarker.Auto();
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        List<IGameplayEffectSource> sources = new();
        using (SelectedTraitsMarker.Auto())
            sources.AddRange(actor.Progression?.ResolveSelectedTraits()
                ?? Array.Empty<CharacterTraitSO>());
        if (actor.Progression != null)
        {
            bool hasAcquiredEffects;
            using (AcquiredCaptureMarker.Auto())
                hasAcquiredEffects = actor.Progression.HasActiveAcquiredTraitEffects();
            if (hasAcquiredEffects)
            {
                CharacterAcquiredTraitSettingsSO settings;
                using (AcquiredSettingsMarker.Auto())
                {
                    CharacterAcquiredTraitSettingsSO[] authoredSettings =
                        content.GetAll<CharacterAcquiredTraitSettingsSO>()
                        .Where(value => value != null)
                        .ToArray();
                    if (authoredSettings.Length != 1)
                        throw new InvalidOperationException(
                            "Non-empty acquired-trait state requires exactly one authored "
                            + $"settings authority, but found {authoredSettings.Length}.");
                    settings = authoredSettings[0];
                }
                IReadOnlyList<CharacterAcquiredTraitModuleSO> modules;
                using (AcquiredModulesMarker.Auto())
                    modules = content.GetAll<CharacterAcquiredTraitModuleSO>();
                using (AcquiredProjectMarker.Auto())
                    sources.AddRange(actor.Progression.ProjectOwnedAcquiredTraitEffects(settings, modules));
            }
            using (SkillDrawbackMarker.Auto())
                sources.AddRange(CharacterSkillDrawbackEffectSourceProjection.Project(actor.Progression));
        }
        using (SpeciesMarker.Auto())
        {
            CharacterSpeciesId speciesId = actor.profile?.PhenotypeSpeciesId ?? default;
            IReadOnlyList<CharacterSpeciesSO> speciesDefinitions = content.GetAll<CharacterSpeciesSO>();
            for (int index = 0; index < speciesDefinitions.Count; index++)
            {
                CharacterSpeciesSO species = speciesDefinitions[index];
                if (species == null || !species.DefinitionId.Equals(speciesId))
                    continue;
                sources.Add(species);
                break;
            }
        }

        using (EquipmentMarker.Auto())
            sources.AddRange(equipment.GetEquipmentSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (SurgicalMarker.Auto())
            sources.AddRange(surgicalParts.GetInstalledPartSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (StatusMarker.Auto())
            sources.AddRange(transient.GetStatusSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (ResearchMarker.Auto())
            sources.AddRange(transient.GetCompletedResearchSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (SourceSortMarker.Auto())
            return SortSourcesForRead(sources);
    }

    internal static IGameplayEffectSource[] SortSourcesForRead(List<IGameplayEffectSource> sources)
    {
        sources.RemoveAll(value => value == null);
        if (sources.Count == 0) return Array.Empty<IGameplayEffectSource>();
        if (sources.Count == 1)
        {
            _ = sources[0].SourceRef; // Retain source-reference validation.
            return new[] { sources[0] };
        }
        if (sources.Count == 2)
        {
            GameplayEffectSourceRef first = sources[0].SourceRef, second = sources[1].SourceRef;
            int order = ((int)first.Kind).CompareTo((int)second.Kind);
            if (order == 0) order = StringComparer.Ordinal.Compare(first.SourceId, second.SourceId);
            return order <= 0 ? new[] { sources[0], sources[1] } : new[] { sources[1], sources[0] };
        }
        return sources.OrderBy(value => (int)value.SourceRef.Kind)
            .ThenBy(value => value.SourceRef.SourceId, StringComparer.Ordinal).ToArray();
    }

    public float ProjectIncrementalMultiplier(
        CharacterActor actor,
        string targetId,
        GameplayEffectContext context = null)
    {
        if (actor == null) return 1f;
        GameplayEffectContext effectiveContext = (context
                ?? new GameplayEffectContext())
            .WithConditions(extremeTraits.GetActiveConditionIds(
                actor,
                gameClock.Time));
        IGameplayEffectSource[] sources = CollectSourcesArray(actor);
        // This public query returns a number. Both factors use the same live
        // source read; no explanation snapshot or revision key is consumed.
        if (string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
        string normalizedTarget = targetId.Trim();
        float complete = CharacterGameplayEffectProjector.ResolveValue(
            normalizedTarget, 1f, sources, effectiveContext);
        float embedded = CharacterGameplayEffectProjector.ResolveValue(
            targetId,
            1f,
            sources.Where(source => source.SourceRef.Kind
                is GameplayEffectSourceKind.Trait
                or GameplayEffectSourceKind.Species),
            new GameplayEffectContext());
        return CharacterIncrementalGameplayEffectAuthority.Resolve(
            complete,
            embedded);
    }

    /// <summary>
    /// Projects one canonical detailed-stat value from every live gameplay-effect
    /// source. Domain systems use this query when they own the base value and no
    /// legacy CharacterModelModifiers field has already embedded trait/species
    /// effects. The returned value is the authoritative domain input; callers must
    /// not inspect trait IDs or bindings again.
    /// </summary>
    public GameplayEffectProjectionResult ProjectValue(
        CharacterActor actor,
        string targetId,
        float baseValue,
        GameplayEffectContext context = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException(
                "Gameplay effect target id is required.",
                nameof(targetId));
        if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
            throw new ArgumentOutOfRangeException(nameof(baseValue));

        string normalizedTarget = targetId.Trim();
        CharacterDerivedStatsSnapshot snapshot = Project(
            actor,
            new Dictionary<string, float>(StringComparer.Ordinal)
            {
                [normalizedTarget] = baseValue
            },
            context);
        return new GameplayEffectProjectionResult(
            snapshot.Get(normalizedTarget, baseValue),
            snapshot.Contributions);
    }

    private string BuildRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context)
        => BuildRevisionKeyCore(actor, sources, baseValues, context, false, out _);

    private string BuildRevisionKeyCore(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        bool useCache,
        out CharacterDerivedStatsSnapshot cached)
        => WriteRevisionKey(actor, sources, baseValues, context, useCache, null, out cached);

    private string WriteRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        bool useCache,
        GameplayEffectBindingOrderRead bindingOrder,
        out CharacterDerivedStatsSnapshot cached)
    {
        cached = null;
        using var keyObservation = RevisionKeyMarker.Auto();
        System.Text.StringBuilder value = System.Threading.Interlocked.Exchange(ref revisionKeyBuffer, null)
            ?? new System.Text.StringBuilder(1024);
        try
        {
            using (KeyIdentityMarker.Auto())
                Append(value, actor.Identity?.PersistentId);
            int sourceIndex = 0;
            foreach (IGameplayEffectSource source in sources)
            {
                using (KeySourceHeaderMarker.Auto())
                {
                    Append(value, ((int)source.SourceRef.Kind).ToString());
                    Append(value, source.SourceRef.SourceId);
                }
                using (KeyBindingSegmentMarker.Auto())
                {
                    IReadOnlyList<GameplayEffectBinding> effects = source.Effects
                        ?? Array.Empty<GameplayEffectBinding>();
                    Type effectsType = effects.GetType();
                    if ((effectsType == typeof(GameplayEffectBinding[])
                            || effectsType == typeof(List<GameplayEffectBinding>))
                        && effects.Count <= 1)
                    {
                        GameplayEffectBinding only = effects.Count == 0 ? null : effects[0];
                        if (only != null) AppendBinding(value, only);
                    }
                    else
                    {
                        IEnumerable<GameplayEffectBinding> ordered = bindingOrder == null
                            ? effects.Where(item => item != null).OrderBy(item => item.bindingId, StringComparer.Ordinal)
                            : bindingOrder.GetOrderedBindings(sourceIndex, effects);
                        foreach (GameplayEffectBinding binding in ordered)
                            AppendBinding(value, binding);
                    }
                }
                sourceIndex++;
            }
            using (KeyContextSegmentMarker.Auto())
                foreach (string condition in context.ActiveConditionIds
                             .OrderBy(item => item, StringComparer.Ordinal))
                    Append(value, condition);
            using (KeyBaseValuesSegmentMarker.Auto())
                foreach (KeyValuePair<string, float> item in baseValues
                             .OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    Append(value, item.Key);
                    AppendRoundTrip(value, item.Value);
                }
            if (useCache && value.Length <= MaximumBuilderLookupLength)
            {
                using (CacheLookupMarker.Auto())
                    if (cache.TryGetValue(value, out cached))
                        return cached.RevisionKey;
            }
            string text;
            using (KeyFinalTextMarker.Auto())
                text = value.ToString();
            // Large keys retain the materialized-string path and remain valid.
            if (useCache && value.Length > MaximumBuilderLookupLength)
                using (CacheLookupMarker.Auto())
                    cache.TryGetValue(text, out cached);
            return text;
        }
        finally
        {
            // One owner-local scratch buffer; nested calls lease a different instance.
            // Large keys remain valid but must not enlarge the retained scratch budget.
            if (value.Capacity <= MaximumRetainedKeyCapacity)
            {
                value.Clear();
                System.Threading.Interlocked.CompareExchange(ref revisionKeyBuffer, value, null);
            }
        }
    }

    private sealed class RevisionKeyComparer : IEqualityComparer<object>
    {
        internal static readonly RevisionKeyComparer Instance = new();
        private const int CopyWindow = 256;

        public new bool Equals(object left, object right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left is string leftText && right is string rightText)
                return StringComparer.Ordinal.Equals(leftText, rightText);
            if (left is string storedLeft && right is System.Text.StringBuilder lookupRight)
                return Matches(storedLeft, lookupRight);
            if (right is string storedRight && left is System.Text.StringBuilder lookupLeft)
                return Matches(storedRight, lookupLeft);
            int length = Length(left);
            if (length != Length(right)) return false;
            Span<char> leftWindow = stackalloc char[CopyWindow];
            Span<char> rightWindow = stackalloc char[CopyWindow];
            for (int offset = 0; offset < length; offset += CopyWindow)
            {
                int count = Math.Min(CopyWindow, length - offset);
                Copy(left, offset, leftWindow, count);
                Copy(right, offset, rightWindow, count);
                if (!leftWindow.Slice(0, count).SequenceEqual(rightWindow.Slice(0, count)))
                    return false;
            }
            return true;
        }

        public int GetHashCode(object key)
        {
            int length = Length(key);
            if (length > MaximumBuilderLookupLength)
            {
                // Production supplies only materialized strings above the lookup budget.
                // Keep their original ordinal hashing cost as well as their key text.
                string largeText = key as string ?? ((System.Text.StringBuilder)key).ToString();
                return StringComparer.Ordinal.GetHashCode(largeText);
            }
            uint hash = 2166136261;
            if (key is string text)
            {
                for (int i = 0; i < text.Length; i++)
                    hash = unchecked((hash ^ text[i]) * 16777619);
            }
            else
            {
                var builder = (System.Text.StringBuilder)key;
                Span<char> window = stackalloc char[CopyWindow];
                for (int offset = 0; offset < length; offset += CopyWindow)
                {
                    int count = Math.Min(CopyWindow, length - offset);
                    builder.CopyTo(offset, window, count);
                    for (int i = 0; i < count; i++)
                        hash = unchecked((hash ^ window[i]) * 16777619);
                }
            }
            return unchecked((int)hash);
        }

        private static bool Matches(string stored, System.Text.StringBuilder lookup)
        {
            if (stored.Length != lookup.Length) return false;
            Span<char> window = stackalloc char[CopyWindow];
            for (int offset = 0; offset < stored.Length; offset += CopyWindow)
            {
                int count = Math.Min(CopyWindow, stored.Length - offset);
                lookup.CopyTo(offset, window, count);
                if (!window.Slice(0, count).SequenceEqual(stored.AsSpan(offset, count)))
                    return false;
            }
            return true;
        }

        private static int Length(object key) => key switch
        {
            string text => text.Length,
            System.Text.StringBuilder builder => builder.Length,
            _ => throw new ArgumentException("Revision-key lookup requires string or StringBuilder.", nameof(key))
        };

        private static void Copy(object key, int offset, Span<char> target, int count)
        {
            if (key is string text)
                text.AsSpan(offset, count).CopyTo(target);
            else
                ((System.Text.StringBuilder)key).CopyTo(offset, target, count);
        }
    }

    private static void AppendBinding(System.Text.StringBuilder target, GameplayEffectBinding binding)
    {
        Append(target, binding.bindingId);
        Append(target, binding.definition?.EffectId);
        Append(target, binding.definition?.TargetId);
        AppendRoundTrip(target, binding.value);
        Append(target, binding.condition?.ConditionId);
    }

    private static void AppendRoundTrip(System.Text.StringBuilder target, float value)
    {
        // Invariant Single R has at most nine significant digits plus sign,
        // decimal point and exponent; 32 also covers NaN and infinities.
        Span<char> formatted = stackalloc char[32];
        if (!value.TryFormat(formatted, out int written, "R",
                System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Invariant Single R exceeded the revision-key format bound.");
        AppendLength(target, written);
        target.Append(':')
            .Append(formatted.Slice(0, written))
            .Append('|');
    }

    private static void Append(System.Text.StringBuilder target, string value)
    {
        string normalized = value ?? string.Empty;
        AppendLength(target, normalized.Length);
        target.Append(':')
            .Append(normalized)
            .Append('|');
    }

    private static void AppendLength(System.Text.StringBuilder target, int length)
    {
        // String/span lengths are nonnegative Int32 values: at most ten decimal digits.
        // Default formatting keeps the existing Append(Int32) culture semantics.
        Span<char> formatted = stackalloc char[10];
        if (!length.TryFormat(formatted, out int written))
            throw new InvalidOperationException("Nonnegative Int32 length exceeded the revision-key format bound.");
        target.Append(formatted.Slice(0, written));
    }
}

public sealed class NeutralCharacterSurgicalPartGameplayEffectSourceQuery :
    ICharacterSurgicalPartGameplayEffectSourceQuery
{
    public static readonly NeutralCharacterSurgicalPartGameplayEffectSourceQuery
        Instance = new();
    private NeutralCharacterSurgicalPartGameplayEffectSourceQuery() { }

    public IReadOnlyList<IGameplayEffectSource> GetInstalledPartSources(
        CharacterActor actor) => Array.Empty<IGameplayEffectSource>();
}
