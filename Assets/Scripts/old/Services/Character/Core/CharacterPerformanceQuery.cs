using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;

public interface ICharacterPerformanceQuery
{
    CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor);
    CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        float contextFactor = 1f,
        GameplayEffectContext effectContext = null);
    CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        CharacterPerformanceEvaluationContext context);
    CharacterPerformanceSnapshot EvaluateWork(
        CharacterActor actor,
        WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context);
    IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(
        CharacterActor actor,
        CharacterPerformanceFormulaDomain domain);
    IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(
        CharacterActor actor,
        IReadOnlyList<string> formulaIds,
        CharacterPerformanceEvaluationContext context = null);
    // Same numeric results, applicability, failures and query order; display traces may be omitted.
    IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(
        CharacterActor actor,
        IReadOnlyList<string> formulaIds,
        CharacterPerformanceEvaluationContext context = null);
}

public interface ICharacterGameplayEffectValueQuery
{
    GameplayEffectProjectionResult ProjectGameplayEffectValue(
        CharacterActor actor,
        string targetId,
        float baseValue,
        GameplayEffectContext context = null);
}

// One synchronous actor read shares source membership and default conditions.
// Each projection still receives its own values and explicit condition context.
internal interface ICharacterPerformanceReadProjectionQuery
{
    CharacterDerivedStatsSnapshotProjector.ReadProjection CreateReadProjection(CharacterActor actor);
    bool OwnsReadProjection(CharacterDerivedStatsSnapshotProjector.ReadProjection read);
    CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValuesForRead(
        CharacterActor actor, CharacterDerivedStatsSnapshotProjector.ReadProjection read);
    CharacterPerformanceSnapshot EvaluateValueForRead(CharacterActor actor, string formulaId,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read);
    CharacterPerformanceSnapshot EvaluateWorkValueForRead(CharacterActor actor, WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel, CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities, CharacterDerivedStatsSnapshotProjector.ReadProjection read);
    IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValuesForRead(
        CharacterActor actor, IReadOnlyList<string> formulaIds,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        CharacterPerformanceEvaluationContext context = null);
    GameplayEffectProjectionResult ProjectGameplayEffectValueForRead(
        CharacterActor actor, string targetId, float baseValue,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        GameplayEffectContext context = null, bool includeTrace = true);
}

public sealed class CharacterPerformanceEvaluationContext
{
    private GameplayEffectContext gameplayEffectContext;
    public float ContextFactor { get; set; } = 1f;
    public GameplayEffectContext GameplayEffectContext
    {
        get => gameplayEffectContext ?? GameplayEffectContextFactory?.Invoke();
        set => gameplayEffectContext = value;
    }
    // Evaluations may reuse this context after gameplay changes. Do not retain
    // a generated condition snapshot beyond the synchronous projection.
    internal Func<GameplayEffectContext> GameplayEffectContextFactory { get; set; }
    public string PrimaryProficiencyOverride { get; set; } = string.Empty;
    public string SecondaryProficiencyOverride { get; set; } = string.Empty;
}

public sealed class CharacterPerformanceFormulaCatalog
{
    private readonly IReadOnlyDictionary<string, CharacterPerformanceFormulaDefinitionSO> formulas;
    private readonly IReadOnlyDictionary<string, CharacterPerformanceFormulaDefinitionSO> workFormulas;

    public CharacterPerformanceFormulaCatalog(IGameContentDefinitionSource content)
    {
        if (content == null) throw new ArgumentNullException(nameof(content));
        CharacterPerformanceFormulaDefinitionSO[] authored = content
            .GetAll<CharacterPerformanceFormulaDefinitionSO>()
            .Where(value => value != null)
            .ToArray();
        List<string> errors = authored
            .SelectMany(value => value.ValidateDefinition()
                .Select(error => $"{value.name}: {error}"))
            .ToList();
        HashSet<string> knownWorkTypeIds = BuiltInWorkTypeIds.All
            .Select(value => value.Value)
            .ToHashSet(StringComparer.Ordinal);
        errors.AddRange(authored
            .Where(value => value.ExecutionWorkTypeId.Length > 0
                && !knownWorkTypeIds.Contains(value.ExecutionWorkTypeId))
            .Select(value =>
                $"{value.name}: Formula '{value.FormulaId}' references unknown "
                + $"execution work type '{value.ExecutionWorkTypeId}'."));
        HashSet<string> authoredGameplayEffectTargetIds = content
            .GetAll<GameplayEffectDefinitionSO>()
            .Where(value => value != null && value.TargetId.Length > 0)
            .Select(value => value.TargetId)
            .ToHashSet(StringComparer.Ordinal);
        errors.AddRange(authored
            .Where(value => value.GameplayEffectTargetId.Length > 0
                && !authoredGameplayEffectTargetIds.Contains(
                    value.GameplayEffectTargetId))
            .Select(value =>
                $"{value.name}: Formula '{value.FormulaId}' references unknown "
                + $"gameplay-effect target '{value.GameplayEffectTargetId}'."));
        errors.AddRange(authored
            .Where(value => value.GameplayEffectTargetId.Length > 0
                && !GameplayEffectTargetIds.IsCharacterPerformanceFormulaTarget(
                    value.GameplayEffectTargetId))
            .Select(value =>
                $"{value.name}: Formula '{value.FormulaId}' references "
                + $"gameplay-effect target '{value.GameplayEffectTargetId}' "
                + "without a registered performance consumer."));
        IGrouping<string, CharacterPerformanceFormulaDefinitionSO>[] duplicates = authored
            .GroupBy(value => value.FormulaId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .ToArray();
        errors.AddRange(duplicates.Select(group =>
            $"Duplicate performance formula id '{group.Key}'."));
        IGrouping<string, CharacterPerformanceFormulaDefinitionSO>[] duplicateWorkMappings = authored
            .Where(value => value.ExecutionWorkTypeId.Length > 0)
            .GroupBy(
                value => WorkKey(value.ExecutionWorkTypeId, value.ResultChannel),
                StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .ToArray();
        errors.AddRange(duplicateWorkMappings.Select(group =>
            $"Duplicate work performance mapping '{group.Key}': "
            + string.Join(",", group.Select(value => value.FormulaId))));
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Character performance formula catalog is invalid:\n"
                + string.Join("\n", errors));
        }
        formulas = authored.ToDictionary(value => value.FormulaId, StringComparer.Ordinal);
        workFormulas = authored
            .Where(value => value.ExecutionWorkTypeId.Length > 0)
            .ToDictionary(
                value => WorkKey(value.ExecutionWorkTypeId, value.ResultChannel),
                StringComparer.Ordinal);
    }

    public IReadOnlyList<CharacterPerformanceFormulaDefinitionSO> All =>
        formulas.Values.OrderBy(value => value.FormulaId, StringComparer.Ordinal).ToArray();

    public CharacterPerformanceFormulaDefinitionSO Require(string formulaId)
    {
        string normalized = formulaId?.Trim() ?? string.Empty;
        return formulas.TryGetValue(normalized, out CharacterPerformanceFormulaDefinitionSO value)
            ? value
            : throw new KeyNotFoundException(
                $"Character performance formula '{normalized}' is not authored.");
    }

    public CharacterPerformanceFormulaDefinitionSO RequireWork(
        WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel)
    {
        if (!workTypeId.IsValid)
            throw new ArgumentException(
                "A valid work type id is required.",
                nameof(workTypeId));
        string key = WorkKey(workTypeId.Value, resultChannel);
        return workFormulas.TryGetValue(
                key,
                out CharacterPerformanceFormulaDefinitionSO value)
            ? value
            : throw new KeyNotFoundException(
                $"No authored performance formula maps work '{workTypeId.Value}' "
                + $"to channel '{resultChannel}'.");
    }

    private static string WorkKey(
        string workTypeId,
        CharacterPerformanceResultChannel resultChannel) =>
        $"{workTypeId?.Trim()}|{(int)resultChannel}";
}

public sealed class CharacterPerformanceQuery :
    ICharacterPerformanceQuery,
    ICharacterGameplayEffectValueQuery,
    ICharacterPerformanceReadProjectionQuery,
    ICharacterPerformanceValueQuery
{
    private static readonly ProfilerMarker AnatomyInputMarker = new("CharacterPerformance.Capacities.AnatomyInput");
    private static readonly ProfilerMarker CapacityProfileMarker = new("CharacterPerformance.Capacities.Profile");
    private static readonly ProfilerMarker CapacityNodeIndexMarker = new("CharacterPerformance.Capacities.NodeIndex");
    private static readonly ProfilerMarker CapacityBaseMarker = new("CharacterPerformance.Capacities.BaseValues");
    private static readonly ProfilerMarker CapacityEffectsMarker = new("CharacterPerformance.Capacities.EffectProjection");
    private static readonly ProfilerMarker CapacityApplyMarker = new("CharacterPerformance.Capacities.Apply");
    private static readonly ProfilerMarker CapacityAssembleMarker = new("CharacterPerformance.Capacities.Assemble");
    private static readonly CharacterFunctionalCapacityId[] CapacityIds = (CharacterFunctionalCapacityId[])Enum.GetValues(typeof(CharacterFunctionalCapacityId));
    private const float DefaultRequiredThreshold = 0.10f;
    private static readonly ProfilerMarker FunctionalCapacitiesMarker =
        new("CharacterPerformance.FunctionalCapacities");
    private static readonly ProfilerMarker ValueSingleMarker = new("CharacterPerformance.Value.Single");
    private static readonly ProfilerMarker ValueWorkMarker = new("CharacterPerformance.Value.Work");
    private static readonly ProfilerMarker ValueCapacitiesMarker = new("CharacterPerformance.Value.Capacities");

    private readonly IAnatomyHealthRuntime anatomy;
    private readonly IAnatomyProfileCatalog anatomyProfiles;
    private readonly ICharacterProficiencyQuery proficiencies;
    private readonly IGameCalendar calendar;
    private readonly CharacterDerivedStatsSnapshotProjector gameplayEffects;
    private readonly CharacterPerformanceFormulaCatalog formulas;
    private readonly IHeritableTraitEffectQuery heritableTraits;

    public CharacterPerformanceQuery(
        IAnatomyHealthRuntime anatomy,
        IAnatomyProfileCatalog anatomyProfiles,
        ICharacterProficiencyQuery proficiencies,
        IGameCalendar calendar,
        CharacterDerivedStatsSnapshotProjector gameplayEffects,
        CharacterPerformanceFormulaCatalog formulas,
        IHeritableTraitEffectQuery heritableTraits)
    {
        this.anatomy = anatomy ?? throw new ArgumentNullException(nameof(anatomy));
        this.anatomyProfiles = anatomyProfiles
            ?? throw new ArgumentNullException(nameof(anatomyProfiles));
        this.proficiencies = proficiencies
            ?? throw new ArgumentNullException(nameof(proficiencies));
        this.calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        this.gameplayEffects = gameplayEffects
            ?? throw new ArgumentNullException(nameof(gameplayEffects));
        this.formulas = formulas ?? throw new ArgumentNullException(nameof(formulas));
        this.heritableTraits = heritableTraits ?? throw new ArgumentNullException(nameof(heritableTraits));
    }

    public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(
        CharacterActor actor) => GetFunctionalCapacities(actor, null);

    CharacterFunctionalCapacitySnapshot ICharacterPerformanceValueQuery.GetFunctionalCapacitiesValues(CharacterActor actor)
    {
        using var sample = ValueCapacitiesMarker.Auto();
        return GetFunctionalCapacities(actor, gameplayEffects.CreateReadProjection(actor), includeTrace: false);
    }

    private CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(
        CharacterActor actor, CharacterDerivedStatsSnapshotProjector.ReadProjection read, bool includeTrace = true)
    {
        using var sample = FunctionalCapacitiesMarker.Auto();
        var values = CalculateFunctionalCapacityValues(actor, read, includeTrace);
        using (CapacityAssembleMarker.Auto()) return new CharacterFunctionalCapacitySnapshot(values);
    }

    private List<CharacterFunctionalCapacityValue> CalculateFunctionalCapacityValues(
        CharacterActor actor, CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        bool includeTrace, IReadOnlyList<CharacterPerformanceCapacityInput> requiredInputs = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        var capacityQuery = !includeTrace ? anatomy as ICharacterAnatomyCapacityQuery : null;
        bool scalarAnatomy = capacityQuery != null && capacityQuery.IsOwnedBy(anatomyProfiles);
        AnatomyHealthSnapshot anatomySnapshot;
        using (AnatomyInputMarker.Auto()) anatomySnapshot = scalarAnatomy
            ? capacityQuery.GetAnatomyCapacitySnapshot(actor) : anatomy.GetAnatomySnapshot(actor);
        AnatomyProfileDefinition profile;
        using (CapacityProfileMarker.Auto())
            if (!anatomyProfiles.TryGet(
                    anatomySnapshot.ProfileId,
                    out profile))
            {
                throw new InvalidOperationException(
                    $"Anatomy profile '{anatomySnapshot.ProfileId}' is not available for character "
                    + $"'{actor.Identity?.PersistentId}'.");
            }

        Dictionary<string, AnatomyNodeHealthState> nodeStates = null;
        AnatomyFunction producedFunctions = 0;
        using (CapacityNodeIndexMarker.Auto())
        {
            if (scalarAnatomy)
                foreach (AnatomyNodeDefinition node in profile.Nodes) producedFunctions |= node.ExpandedFunctions;
            else
                nodeStates = anatomySnapshot.Nodes
                    .Where(value => value != null && !string.IsNullOrWhiteSpace(value.nodeId))
                    .ToDictionary(value => value.nodeId, StringComparer.Ordinal);
        }
        List<CharacterFunctionalCapacityValue> values = new();
        Dictionary<string, float> baseValues = new(StringComparer.Ordinal);
        List<(int Index, CharacterFunctionalCapacityId Id,
            List<CharacterPerformanceContributionTrace> Trace)> pending = new();
        using (CapacityBaseMarker.Auto())
        {
            foreach (CharacterFunctionalCapacityId capacityId in CapacityIds)
            {
                if (requiredInputs != null)
                {
                    bool requested = false;
                    for (int index = 0; index < requiredInputs.Count; index++)
                        if (requiredInputs[index].CapacityId == capacityId) { requested = true; break; }
                    if (!requested) continue;
                }
                float value;
                List<CharacterPerformanceContributionTrace> trace = null;
                bool hasProducer;
                if (scalarAnatomy)
                {
                    hasProducer = (producedFunctions & ToAnatomyFunction(capacityId)) != 0;
                    value = anatomySnapshot.Get(capacityId);
                }
                else hasProducer = TryCalculateAnatomyBaseValue(profile, nodeStates, capacityId, includeTrace,
                    out value, out trace);
                if (!hasProducer)
                {
                    if (capacityId == CharacterFunctionalCapacityId.ArcaneConduction)
                    {
                        throw new InvalidOperationException(
                            $"Anatomy profile '{profile.ProfileId}' has no arcane-conduction producer. "
                            + "Arcane conduction must be numeric for every species.");
                    }
                    if (!profile.TryGetNotApplicableReason(capacityId, out string reason))
                    {
                        throw new InvalidOperationException(
                            $"Anatomy profile '{profile.ProfileId}' has neither a producer nor "
                            + $"an explicit N/A reason for {CharacterFunctionalCapacityIds.GetStableId(capacityId)}.");
                    }
                    values.Add(new CharacterFunctionalCapacityValue(
                        capacityId,
                        false,
                        0f,
                        reason,
                        Array.Empty<CharacterPerformanceContributionTrace>()));
                    continue;
                }

                if (capacityId == CharacterFunctionalCapacityId.PowerCirculation)
                {
                    value = anatomySnapshot.PowerCirculation;
                    trace?.Add(new CharacterPerformanceContributionTrace
                    {
                        SourceKind = "health-state",
                        SourceId = "blood-loss",
                        TargetId = CharacterFunctionalCapacityIds.PowerCirculation,
                        AuthoredValue = 1f,
                        AppliedValue = value,
                        Detail = "Power circulation includes current blood-loss pressure."
                    });
                }
                string targetId = CharacterFunctionalCapacityIds.GetStableId(capacityId);
                baseValues.Add(targetId, value);
                pending.Add((values.Count, capacityId, trace));
                values.Add(default);
            }
        }

        // All capacities share one immutable source/context snapshot for this
        // query. Recollecting it per target repeats anatomy/equipment/trait
        // projections without observing any intervening owner command.
        CharacterDerivedStatsSnapshot projection = null;
        bool numericRead = !includeTrace && read != null;
        using (CapacityEffectsMarker.Auto())
        {
            if (numericRead)
            {
                // Owned scalar anatomy has validated finite bases. Project its
                // selected targets together; node compatibility keeps its order.
                if (requiredInputs == null || scalarAnatomy && pending.Count > 1)
                    baseValues = read.ProjectNumericValues(baseValues);
                else
                    foreach (var capacity in pending)
                    {
                        string target = CharacterFunctionalCapacityIds.GetStableId(capacity.Id);
                        baseValues[target] = read.ProjectNumericValue(target, baseValues[target]);
                    }
            }
            else projection = read == null ? gameplayEffects.Project(actor, baseValues) : read.Project(baseValues);
        }
        IReadOnlyList<GameplayEffectContribution> contributionSnapshot = null;
        using (CapacityApplyMarker.Auto())
        {
            foreach (var capacity in pending)
            {
                string targetId = CharacterFunctionalCapacityIds.GetStableId(capacity.Id);
                float value = numericRead ? baseValues[targetId] : projection.Values[targetId];
                string hereditaryCapacity = capacity.Id switch
                {
                    CharacterFunctionalCapacityId.PhysicalPower => "joints",
                    CharacterFunctionalCapacityId.PrecisionManipulation => "dexterity",
                    CharacterFunctionalCapacityId.PhysicalMobility => "mobility",
                    _ => null
                };
                if (hereditaryCapacity != null)
                {
                    float multiplier = HeritableMultiplier(actor, HeritableTraitConsequenceKind.AnatomyCapacity,
                        hereditaryCapacity);
                    value *= multiplier;
                    capacity.Trace?.Add(new CharacterPerformanceContributionTrace
                    {
                        SourceKind = "heritable-trait", SourceId = hereditaryCapacity,
                        TargetId = targetId, AuthoredValue = multiplier, AppliedValue = multiplier,
                        Detail = "expressed hereditary capacity; capped modifier"
                    });
                }
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                    throw new InvalidOperationException(
                        $"Capacity projection '{targetId}' produced invalid value {value} "
                        + $"for character '{actor.Identity?.PersistentId}'.");
                if (includeTrace)
                {
                    // The public getter detaches the whole contribution graph. Reuse
                    // that detached read only within this query; row traces stay separate.
                    contributionSnapshot ??= projection.Contributions;
                    capacity.Trace.AddRange(contributionSnapshot.Where(contribution =>
                        string.Equals(contribution.Definition?.TargetId, targetId, StringComparison.Ordinal))
                        .Select(contribution =>
                        new CharacterPerformanceContributionTrace
                        {
                            SourceKind = contribution.Source.Kind.ToString(),
                            SourceId = contribution.Source.SourceId,
                            TargetId = targetId,
                            AuthoredValue = contribution.AuthoredValue,
                            AppliedValue = contribution.AppliedValue,
                            Detail = contribution.Suppressed
                                ? $"suppressed: {contribution.SuppressionReason}"
                                : contribution.EffectId
                        }));
                }
                values[capacity.Index] = new CharacterFunctionalCapacityValue(
                    capacity.Id,
                    true,
                    value,
                    string.Empty,
                    capacity.Trace);
            }
        }
        return values;
    }

    public CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        float contextFactor = 1f,
        GameplayEffectContext effectContext = null) => Evaluate(
            actor,
            formulaId,
            new CharacterPerformanceEvaluationContext
            {
                ContextFactor = contextFactor,
                GameplayEffectContext = effectContext
            });

    public CharacterPerformanceSnapshot Evaluate(
        CharacterActor actor,
        string formulaId,
        CharacterPerformanceEvaluationContext context) =>
        EvaluateCore(actor, formulaId, context, includeTrace: true);

    CharacterPerformanceSnapshot ICharacterPerformanceValueQuery.EvaluateValue(
        CharacterActor actor, string formulaId, CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities)
    {
        using var sample = ValueSingleMarker.Auto();
        return EvaluateCore(actor, formulaId, context, includeTrace: false, capacities);
    }

    private CharacterPerformanceSnapshot EvaluateCore(
        CharacterActor actor, string formulaId, CharacterPerformanceEvaluationContext context,
        bool includeTrace, CharacterFunctionalCapacitySnapshot capacities = null,
        CharacterDerivedStatsSnapshotProjector.ReadProjection sharedRead = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        context ??= new CharacterPerformanceEvaluationContext();
        float contextFactor = context.ContextFactor;
        if (float.IsNaN(contextFactor) || float.IsInfinity(contextFactor)
            || contextFactor < 0f)
            throw new ArgumentOutOfRangeException(nameof(contextFactor));
        CharacterPerformanceFormulaDefinitionSO formula = formulas.Require(formulaId);
        if (sharedRead != null) ValidateReadProjection(actor, sharedRead);
        var read = sharedRead ?? gameplayEffects.CreateReadProjection(actor);
        IReadOnlyList<CharacterFunctionalCapacityValue> selectedValues = null;
        if (capacities == null)
        {
            if (includeTrace)
                capacities = GetFunctionalCapacities(actor, read, includeTrace);
            else
            {
                using var sample = FunctionalCapacitiesMarker.Auto();
                var values = CalculateFunctionalCapacityValues(actor, read, includeTrace: false, formula.CapacityInputs);
                using (CapacityAssembleMarker.Auto())
                    selectedValues = values;
            }
        }
        return EvaluateResolvedCore(actor, formula, context, capacities, read,
            copyCapacityTrace: false, includeTrace, selectedValues);
    }

    private CharacterPerformanceSnapshot EvaluateResolved(
        CharacterActor actor, CharacterPerformanceFormulaDefinitionSO formula,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read, bool copyCapacityTrace)
        => EvaluateResolvedCore(actor, formula, context, capacities, read, copyCapacityTrace, includeTrace: true);

    private static CharacterFunctionalCapacityValue RequireSelectedCapacity(
        IReadOnlyList<CharacterFunctionalCapacityValue> values, CharacterFunctionalCapacityId id)
    {
        for (int i = 0; i < values.Count; i++)
            if (values[i].CapacityId == id) return values[i];
        throw new KeyNotFoundException($"Calculated functional capacity '{id}' is missing.");
    }

    private CharacterPerformanceSnapshot EvaluateResolvedCore(
        CharacterActor actor, CharacterPerformanceFormulaDefinitionSO formula,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read, bool copyCapacityTrace, bool includeTrace,
        IReadOnlyList<CharacterFunctionalCapacityValue> selectedValues = null)
    {
        float contextFactor = context.ContextFactor;
        List<CharacterPerformanceContributionTrace> trace = new();
        float weightedTotal = 0f;
        float totalWeight = 0f;
        float bottleneckCap = float.PositiveInfinity;

        foreach (CharacterPerformanceCapacityInput input in formula.CapacityInputs)
        {
            CharacterFunctionalCapacityValue capacity = selectedValues != null
                ? RequireSelectedCapacity(selectedValues, input.CapacityId) : capacities.Get(input.CapacityId);
            if (!capacity.IsApplicable)
            {
                if (includeTrace)
                    trace.Add(new CharacterPerformanceContributionTrace
                    {
                        SourceKind = "capacity-na",
                        SourceId = capacity.StableId,
                        TargetId = formula.FormulaId,
                        Detail = capacity.NonApplicableReason
                    });
                continue;
            }
            if ((input.Role & CharacterPerformanceInputRole.Required) != 0)
            {
                float threshold = input.RequiredThreshold > 0f
                    ? input.RequiredThreshold
                    : DefaultRequiredThreshold;
                if (capacity.Value < threshold)
                {
                    return FailureSnapshot(formula, capacity, threshold, contextFactor, trace);
                }
            }
            if ((input.Role & CharacterPerformanceInputRole.Contribution) != 0
                && input.Weight > 0f)
            {
                weightedTotal += capacity.Value * input.Weight;
                totalWeight += input.Weight;
            }
            if ((input.Role & CharacterPerformanceInputRole.Bottleneck) != 0)
            {
                bottleneckCap = Math.Min(
                    bottleneckCap,
                    0.25f + 0.75f * capacity.Value);
            }
            if (includeTrace)
                trace.AddRange(!copyCapacityTrace ? capacity.Contributions : capacity.Contributions.Select(value =>
                    new CharacterPerformanceContributionTrace
                    {
                        SourceKind = value.SourceKind, SourceId = value.SourceId, TargetId = value.TargetId,
                        AuthoredValue = value.AuthoredValue, AppliedValue = value.AppliedValue, Detail = value.Detail
                    }));
        }

        if (totalWeight <= 0f)
        {
            throw new InvalidOperationException(
                $"Formula '{formula.FormulaId}' has no applicable weighted capacity input.");
        }
        float weightedCapacity = weightedTotal / totalWeight;
        float rawCapacityFactor = Math.Min(weightedCapacity, bottleneckCap);
        float capacityFactor = UsesInverseCapacity(formula.ResultChannel)
            ? 1f / Math.Max(0.05f, rawCapacityFactor)
            : rawCapacityFactor;
        if (!TryResolveProficiencyFactor(
                actor,
                formula,
                context,
                includeTrace ? trace : null,
                out float proficiencyFactor,
                out CharacterPerformanceFailure proficiencyFailure))
        {
            return new CharacterPerformanceSnapshot
            {
                FormulaId = formula.FormulaId,
                DisplayName = formula.DisplayName,
                ResultChannel = formula.ResultChannel,
                BaseValue = formula.BaseValue,
                ContextFactor = contextFactor,
                FunctionalCapacityFactor = capacityFactor,
                WeightedCapacityValue = weightedCapacity,
                BottleneckCap = bottleneckCap,
                Value = 0f,
                IsApplicable = false,
                Failure = proficiencyFailure,
                Contributions = trace
            };
        }
        float effectFactor = 1f;
        if (!string.IsNullOrWhiteSpace(formula.GameplayEffectTargetId))
        {
            if (!includeTrace)
            {
                var effectRead = read ?? gameplayEffects.CreateReadProjection(actor);
                effectFactor = context.GameplayEffectContextFactory == null
                    ? effectRead.ProjectNumericValue(
                        formula.GameplayEffectTargetId, 1f, context.GameplayEffectContext)
                    : effectRead.ProjectNumericValueWithContextFactory(
                        formula.GameplayEffectTargetId, 1f, () => context.GameplayEffectContext);
            }
            else
            {
                GameplayEffectProjectionResult effect = read == null
                    ? gameplayEffects.ProjectValue(actor, formula.GameplayEffectTargetId, 1f, context.GameplayEffectContext)
                    : read.ProjectValue(formula.GameplayEffectTargetId, 1f, context.GameplayEffectContext);
                effectFactor = effect.Value;
                trace.AddRange(effect.Contributions.Select(value =>
                    new CharacterPerformanceContributionTrace
                    {
                        SourceKind = value.Source.Kind.ToString(),
                        SourceId = value.Source.SourceId,
                        TargetId = formula.GameplayEffectTargetId,
                        AuthoredValue = value.AuthoredValue,
                        AppliedValue = value.AppliedValue,
                        Detail = value.Suppressed
                            ? $"suppressed: {value.SuppressionReason}"
                            : value.EffectId
                    }));
            }
        }
        float inheritedFactor = ResolveHeritablePerformance(actor, formula);
        if (includeTrace && inheritedFactor != 1f)
            trace.Add(new CharacterPerformanceContributionTrace
            {
                SourceKind = "heritable-trait", SourceId = "expressed-traits",
                TargetId = formula.FormulaId, AuthoredValue = inheritedFactor,
                AppliedValue = inheritedFactor, Detail = "hereditary performance multiplier"
            });
        float finalValue = formula.BaseValue
            * capacityFactor
            * proficiencyFactor
            * effectFactor
            * inheritedFactor
            * contextFactor;
        return new CharacterPerformanceSnapshot
        {
            FormulaId = formula.FormulaId,
            DisplayName = formula.DisplayName,
            ResultChannel = formula.ResultChannel,
            BaseValue = formula.BaseValue,
            FunctionalCapacityFactor = capacityFactor,
            ProficiencyFactor = proficiencyFactor,
            GameplayEffectFactor = effectFactor,
            ContextFactor = contextFactor,
            WeightedCapacityValue = weightedCapacity,
            BottleneckCap = bottleneckCap,
            Value = finalValue,
            IsApplicable = true,
            Contributions = trace
        };
    }

    public CharacterPerformanceSnapshot EvaluateWork(
        CharacterActor actor,
        WorkTypeId workTypeId,
        CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context)
    {
        CharacterPerformanceFormulaDefinitionSO formula = formulas.RequireWork(
            workTypeId,
            resultChannel);
        return Evaluate(actor, formula.FormulaId, context);
    }

    CharacterPerformanceSnapshot ICharacterPerformanceValueQuery.EvaluateWorkValue(
        CharacterActor actor, WorkTypeId workTypeId, CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context) =>
        ((ICharacterPerformanceValueQuery)this).EvaluateWorkValue(actor, workTypeId, resultChannel, context, null);

    CharacterPerformanceSnapshot ICharacterPerformanceValueQuery.EvaluateWorkValue(
        CharacterActor actor, WorkTypeId workTypeId, CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities)
    {
        using var sample = ValueWorkMarker.Auto();
        CharacterPerformanceFormulaDefinitionSO formula = formulas.RequireWork(workTypeId, resultChannel);
        return EvaluateCore(actor, formula.FormulaId, context, includeTrace: false, capacities);
    }

    private float HeritableMultiplier(CharacterActor actor, HeritableTraitConsequenceKind kind, string target) =>
        CharacterPersistentIdentity.TryGet(actor, out var id)
            ? heritableTraits.GetMultiplier(id, kind, target) : 1f;

    private float ResolveHeritablePerformance(CharacterActor actor, CharacterPerformanceFormulaDefinitionSO formula)
    {
        if (formula.FormulaId == CharacterPerformanceFormulaIds.NutritionEfficiency)
            return HeritableMultiplier(actor, HeritableTraitConsequenceKind.EnvironmentalTolerance, "nutrition");
        if (formula.FormulaId == "performance:survival:cold-exposure")
            return 1f / HeritableMultiplier(actor, HeritableTraitConsequenceKind.EnvironmentalTolerance, "cold");
        if (formula.FormulaId == "performance:survival:heat-exposure")
            return 1f / HeritableMultiplier(actor, HeritableTraitConsequenceKind.EnvironmentalTolerance, "heat");
        if (formula.FormulaId == "performance:medical:wound-recovery"
            || formula.FormulaId == "performance:work:rest:wound-recovery")
            return HeritableMultiplier(actor, HeritableTraitConsequenceKind.AnatomyCapacity, "regeneration");
        if (formula.FormulaId == CharacterPerformanceFormulaIds.RiskDetection)
            return HeritableMultiplier(actor, HeritableTraitConsequenceKind.ManaAffinity, "dream");
        if (formula.ResultChannel == CharacterPerformanceResultChannel.Speed
            && !string.IsNullOrWhiteSpace(formula.ExecutionWorkTypeId))
            return HeritableMultiplier(actor, HeritableTraitConsequenceKind.Aptitude, "work-burst");
        return 1f;
    }

    public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(
        CharacterActor actor,
        CharacterPerformanceFormulaDomain domain) => EvaluateMany(actor, formulas.All
        .Where(value => value.Domain == domain)
        .Select(value => value.FormulaId).ToArray());

    public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(
        CharacterActor actor, IReadOnlyList<string> formulaIds,
        CharacterPerformanceEvaluationContext context = null) =>
        EvaluateManyCore(actor, formulaIds, context, includeTrace: true);

    public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(
        CharacterActor actor, IReadOnlyList<string> formulaIds,
        CharacterPerformanceEvaluationContext context = null) =>
        EvaluateManyCore(actor, formulaIds, context, includeTrace: false);

    CharacterDerivedStatsSnapshotProjector.ReadProjection
        ICharacterPerformanceReadProjectionQuery.CreateReadProjection(CharacterActor actor) =>
        gameplayEffects.CreateReadProjection(actor);

    bool ICharacterPerformanceReadProjectionQuery.OwnsReadProjection(
        CharacterDerivedStatsSnapshotProjector.ReadProjection read) => read != null && read.IsOwnedBy(gameplayEffects);

    private void ValidateReadProjection(CharacterActor actor,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read)
    {
        if (read == null) throw new ArgumentNullException(nameof(read));
        if (!read.IsForActor(actor) || !read.IsOwnedBy(gameplayEffects))
            throw new ArgumentException("Performance read must belong to the same actor and projector.", nameof(read));
    }

    CharacterFunctionalCapacitySnapshot ICharacterPerformanceReadProjectionQuery.GetFunctionalCapacitiesValuesForRead(
        CharacterActor actor, CharacterDerivedStatsSnapshotProjector.ReadProjection read)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        ValidateReadProjection(actor, read);
        using var sample = ValueCapacitiesMarker.Auto();
        return GetFunctionalCapacities(actor, read, includeTrace: false);
    }

    CharacterPerformanceSnapshot ICharacterPerformanceReadProjectionQuery.EvaluateValueForRead(
        CharacterActor actor, string formulaId, CharacterPerformanceEvaluationContext context,
        CharacterFunctionalCapacitySnapshot capacities, CharacterDerivedStatsSnapshotProjector.ReadProjection read)
    {
        using var sample = ValueSingleMarker.Auto();
        return EvaluateCore(actor, formulaId, context, includeTrace: false, capacities,
            read ?? throw new ArgumentNullException(nameof(read)));
    }

    CharacterPerformanceSnapshot ICharacterPerformanceReadProjectionQuery.EvaluateWorkValueForRead(
        CharacterActor actor, WorkTypeId workTypeId, CharacterPerformanceResultChannel resultChannel,
        CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read)
    {
        using var sample = ValueWorkMarker.Auto();
        CharacterPerformanceFormulaDefinitionSO formula = formulas.RequireWork(workTypeId, resultChannel);
        return EvaluateCore(actor, formula.FormulaId, context, includeTrace: false, capacities,
            read ?? throw new ArgumentNullException(nameof(read)));
    }

    IReadOnlyList<CharacterPerformanceSnapshot>
        ICharacterPerformanceReadProjectionQuery.EvaluateManyValuesForRead(
            CharacterActor actor, IReadOnlyList<string> formulaIds,
            CharacterDerivedStatsSnapshotProjector.ReadProjection read,
            CharacterPerformanceEvaluationContext context) =>
        EvaluateManyCore(actor, formulaIds, context, includeTrace: false,
            read ?? throw new ArgumentNullException(nameof(read)));

    private IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyCore(
        CharacterActor actor, IReadOnlyList<string> formulaIds,
        CharacterPerformanceEvaluationContext context, bool includeTrace,
        CharacterDerivedStatsSnapshotProjector.ReadProjection sharedRead = null)
    {
        if (formulaIds == null) throw new ArgumentNullException(nameof(formulaIds));
        if (formulaIds.Count == 0) return Array.Empty<CharacterPerformanceSnapshot>();
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        context ??= new CharacterPerformanceEvaluationContext();
        float contextFactor = context.ContextFactor;
        if (float.IsNaN(contextFactor) || float.IsInfinity(contextFactor) || contextFactor < 0f)
            throw new ArgumentOutOfRangeException(nameof(contextFactor));
        if (sharedRead != null && (!sharedRead.IsForActor(actor) || !sharedRead.IsOwnedBy(gameplayEffects)))
            throw new ArgumentException("Performance read must belong to the same actor and projector.", nameof(sharedRead));
        var read = sharedRead ?? gameplayEffects.CreateReadProjection(actor);
        CharacterFunctionalCapacitySnapshot capacities = null;
        var results = new CharacterPerformanceSnapshot[formulaIds.Count];
        if (!includeTrace && sharedRead != null)
        {
            // Public batches keep the full capacity read; this owned numeric read needs only its formulas' inputs.
            var definitions = new CharacterPerformanceFormulaDefinitionSO[formulaIds.Count];
            var inputs = new List<CharacterPerformanceCapacityInput>();
            for (int index = 0; index < formulaIds.Count; index++)
            {
                var definition = definitions[index] = formulas.Require(formulaIds[index]);
                foreach (var input in definition.CapacityInputs) inputs.Add(input);
            }
            IReadOnlyList<CharacterFunctionalCapacityValue> selected;
            using (FunctionalCapacitiesMarker.Auto())
            {
                var values = CalculateFunctionalCapacityValues(actor, read, includeTrace: false, inputs);
                using (CapacityAssembleMarker.Auto()) selected = values;
            }
            for (int index = 0; index < definitions.Length; index++)
                results[index] = EvaluateResolvedCore(actor, definitions[index], context, null, read,
                    copyCapacityTrace: false, includeTrace: false, selectedValues: selected);
            return results;
        }
        for (int index = 0; index < formulaIds.Count; index++)
        {
            var formula = formulas.Require(formulaIds[index]);
            capacities ??= GetFunctionalCapacities(actor, read, includeTrace);
            results[index] = includeTrace
                ? EvaluateResolved(actor, formula, context, capacities, read, copyCapacityTrace: true)
                : EvaluateResolvedCore(actor, formula, context, capacities, read, copyCapacityTrace: false, includeTrace: false);
        }
        return results;
    }

    public GameplayEffectProjectionResult ProjectGameplayEffectValue(
        CharacterActor actor,
        string targetId,
        float baseValue,
        GameplayEffectContext context = null) =>
        ProjectGameplayEffectValueCore(actor, targetId, baseValue, context, null);

    GameplayEffectProjectionResult ICharacterPerformanceReadProjectionQuery.ProjectGameplayEffectValueForRead(
        CharacterActor actor, string targetId, float baseValue,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read,
        GameplayEffectContext context, bool includeTrace) =>
        ProjectGameplayEffectValueCore(actor, targetId, baseValue, context,
            read ?? throw new ArgumentNullException(nameof(read)), includeTrace);

    private GameplayEffectProjectionResult ProjectGameplayEffectValueCore(
        CharacterActor actor, string targetId, float baseValue, GameplayEffectContext context,
        CharacterDerivedStatsSnapshotProjector.ReadProjection read, bool includeTrace = true)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException(
                "A gameplay-effect target ID is required.",
                nameof(targetId));
        if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
            throw new ArgumentOutOfRangeException(nameof(baseValue));
        if (read != null && !read.IsForActor(actor))
            throw new ArgumentException("Gameplay-effect read must belong to the same actor.", nameof(read));
        string target = targetId.Trim();
        // An alternate source owner retains the original performance projection.
        var projected = !includeTrace && read != null && read.IsOwnedBy(gameplayEffects)
            ? new GameplayEffectProjectionResult(read.ProjectNumericValue(target, baseValue, context),
                Array.Empty<GameplayEffectContribution>())
            : read != null && read.IsOwnedBy(gameplayEffects)
                ? read.ProjectValue(target, baseValue, context)
                : gameplayEffects.ProjectValue(actor, target, baseValue, context);
        float multiplier = target switch
        {
            GameplayEffectTargetIds.MaximumMana =>
                HeritableMultiplier(actor, HeritableTraitConsequenceKind.ManaAffinity, "capacity"),
            GameplayEffectTargetIds.BluntDamageReceived =>
                1f / HeritableMultiplier(actor, HeritableTraitConsequenceKind.AnatomyCapacity, "bone-density"),
            GameplayEffectTargetIds.AirExposure =>
                1f / HeritableMultiplier(actor, HeritableTraitConsequenceKind.EnvironmentalTolerance, "low-oxygen"),
            GameplayEffectTargetIds.RuneTuningSpeed =>
                HeritableMultiplier(actor, HeritableTraitConsequenceKind.Aptitude, "rune-tuning"),
            _ => 1f
        };
        return new GameplayEffectProjectionResult(projected.Value * multiplier, projected.Contributions);
    }

    private bool TryResolveProficiencyFactor(
        CharacterActor actor,
        CharacterPerformanceFormulaDefinitionSO formula,
        CharacterPerformanceEvaluationContext context,
        ICollection<CharacterPerformanceContributionTrace> trace,
        out float factor,
        out CharacterPerformanceFailure failure)
    {
        factor = 1f;
        failure = null;
        if (string.IsNullOrWhiteSpace(formula.PrimaryProficiencyId)) return true;
        if (!TryResolveProficiencyId(
                formula.PrimaryProficiencyId,
                context.PrimaryProficiencyOverride,
                out string primaryId,
                out failure))
            return false;
        float primary = ResolveOneProficiency(
            actor, primaryId, formula.ResultChannel, trace);
        float secondaryWeight = formula.SecondaryProficiencyWeight;
        if (secondaryWeight <= 0f)
        {
            factor = primary;
            return true;
        }
        if (!TryResolveProficiencyId(
                formula.SecondaryProficiencyId,
                context.SecondaryProficiencyOverride,
                out string secondaryId,
                out failure))
            return false;
        float secondary = ResolveOneProficiency(
            actor, secondaryId, formula.ResultChannel, trace);
        factor = primary * (1f - secondaryWeight) + secondary * secondaryWeight;
        return true;
    }

    private static bool TryResolveProficiencyId(
        string authoredId,
        string contextOverride,
        out string resolvedId,
        out CharacterPerformanceFailure failure)
    {
        resolvedId = authoredId?.Trim() ?? string.Empty;
        failure = null;
        if (!resolvedId.StartsWith("selector:", StringComparison.Ordinal))
            return true;
        if (!string.IsNullOrWhiteSpace(contextOverride)
            && contextOverride.StartsWith("proficiency:", StringComparison.Ordinal))
        {
            resolvedId = contextOverride.Trim();
            return true;
        }
        failure = new CharacterPerformanceFailure
        {
            Code = "MissingProficiencyContext",
            Message = $"Performance formula requires '{resolvedId}' from its execution context."
        };
        return false;
    }

    private float ResolveOneProficiency(
        CharacterActor actor,
        string proficiencyId,
        CharacterPerformanceResultChannel resultChannel,
        ICollection<CharacterPerformanceContributionTrace> trace)
    {
        CharacterId characterId = new(actor.Identity?.PersistentId);
        if (!characterId.IsValid)
            throw new InvalidOperationException("Character has no stable id for proficiency projection.");
        CharacterProficiencyId id = new(proficiencyId);
        if (!proficiencies.TryGetProficiency(
                characterId,
                id,
                calendar.AbsoluteHour,
                out CharacterProficiencySnapshot snapshot))
        {
            throw new InvalidOperationException(
                $"Character '{characterId.Value}' has no proficiency '{proficiencyId}'.");
        }
        CharacterProficiencyEffectSnapshot effects =
            ProficiencyProgressionRules.ResolveEffects(snapshot.CurrentMilliExperience);
        float factor = CharacterPerformanceProficiencyFactorAuthority.Resolve(
            resultChannel,
            effects);
        trace?.Add(new CharacterPerformanceContributionTrace
        {
            SourceKind = "proficiency",
            SourceId = proficiencyId,
            TargetId = "performance:proficiency-factor",
            AuthoredValue = snapshot.CurrentExperience,
            AppliedValue = factor,
            Detail = $"{snapshot.Rank}, {snapshot.CurrentExperience} XP"
        });
        return factor;
    }

    private static CharacterPerformanceSnapshot FailureSnapshot(
        CharacterPerformanceFormulaDefinitionSO formula,
        CharacterFunctionalCapacityValue capacity,
        float threshold,
        float contextFactor,
        IReadOnlyList<CharacterPerformanceContributionTrace> trace) => new()
    {
        FormulaId = formula.FormulaId,
        DisplayName = formula.DisplayName,
        ResultChannel = formula.ResultChannel,
        BaseValue = formula.BaseValue,
        ContextFactor = contextFactor,
        Value = 0f,
        IsApplicable = false,
        Failure = new CharacterPerformanceFailure
        {
            Code = "RequiredFunctionalCapacityBelowThreshold",
            CapacityId = capacity.StableId,
            CurrentValue = capacity.Value,
            RequiredValue = threshold,
            Message = $"{CharacterFunctionalCapacityIds.GetDisplayName(capacity.CapacityId)} "
                + $"{capacity.Value:P0} / required {threshold:P0}"
        },
        Contributions = trace.ToArray()
    };

    internal static bool TryCalculateAnatomyBaseValue(AnatomyProfileDefinition profile,
        IReadOnlyDictionary<string, AnatomyNodeHealthState> nodeStates,
        CharacterFunctionalCapacityId capacityId, bool includeTrace,
        out float value, out List<CharacterPerformanceContributionTrace> trace)
    {
        AnatomyFunction function = ToAnatomyFunction(capacityId);
        float weightedTotal = 0f, totalWeight = 0f;
        bool found = false; trace = null;
        var nodes = profile.Nodes;
        for (int i = 0; i < nodes.Count; i++)
        {
            AnatomyNodeDefinition producer = nodes[i];
            if ((producer.ExpandedFunctions & function) == 0) continue;
            found = true;
            float weight = Math.Max(0.01f, producer.CapacityWeight);
            float efficiency = nodeStates.TryGetValue(producer.NodeId, out AnatomyNodeHealthState node)
                ? node.FunctionalEfficiency : 0f;
            weightedTotal += efficiency * weight;
            totalWeight += weight;
            if (includeTrace)
                (trace ??= new()).Add(new CharacterPerformanceContributionTrace
                {
                    SourceKind = "anatomy-node", SourceId = producer.NodeId,
                    TargetId = CharacterFunctionalCapacityIds.GetStableId(capacityId),
                    AuthoredValue = weight, AppliedValue = efficiency * weight,
                    Detail = $"{producer.DisplayName}: efficiency {efficiency:0.###} × weight {weight:0.###}"
                });
        }
        value = totalWeight > 0f ? weightedTotal / totalWeight : 0f;
        return found;
    }

    private static AnatomyFunction ToAnatomyFunction(
        CharacterFunctionalCapacityId capacityId) => capacityId switch
    {
        CharacterFunctionalCapacityId.MentalMaintenance => AnatomyFunction.MentalMaintenance,
        CharacterFunctionalCapacityId.VisualDiscernment => AnatomyFunction.VisualDiscernment,
        CharacterFunctionalCapacityId.AuditorySensing => AnatomyFunction.AuditorySensing,
        CharacterFunctionalCapacityId.RespiratoryExchange => AnatomyFunction.RespiratoryExchange,
        CharacterFunctionalCapacityId.PowerCirculation => AnatomyFunction.PowerCirculation,
        CharacterFunctionalCapacityId.IntakeProcessing => AnatomyFunction.IntakeProcessing,
        CharacterFunctionalCapacityId.PurificationProcessing => AnatomyFunction.PurificationProcessing,
        CharacterFunctionalCapacityId.VitalityResponse => AnatomyFunction.VitalityResponse,
        CharacterFunctionalCapacityId.PhysicalPower => AnatomyFunction.PhysicalPower,
        CharacterFunctionalCapacityId.PrecisionManipulation => AnatomyFunction.PrecisionManipulation,
        CharacterFunctionalCapacityId.PhysicalMobility => AnatomyFunction.PhysicalMobility,
        CharacterFunctionalCapacityId.Communication => AnatomyFunction.Communication,
        CharacterFunctionalCapacityId.ArcaneConduction => AnatomyFunction.ArcaneConduction,
        CharacterFunctionalCapacityId.ImmuneDefense => AnatomyFunction.ImmuneDefense,
        _ => throw new ArgumentOutOfRangeException(nameof(capacityId), capacityId, null)
    };

    private static bool UsesInverseCapacity(
        CharacterPerformanceResultChannel channel) => channel is
        CharacterPerformanceResultChannel.AccidentRisk
        or CharacterPerformanceResultChannel.Consumption
        or CharacterPerformanceResultChannel.Exposure;
}
