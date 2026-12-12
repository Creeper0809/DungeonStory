#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Unity.Profiling;

// B43 bodies are frozen below. Only declaration/definition-validator dispatch
// names change. Getter binding and wrapper creation are warmed outside probes.
internal static class DefinitionValidationB43Reference
{
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitSettingsSO, SettingsReference> settings = new();
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitModuleSO, ModuleReference> modules = new();
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitDrawbackCapabilityDefinition, DrawbackReference> drawbacks = new();
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitSettingsSO, SettingsReference>.CreateValueCallback settingsFactory = value => new SettingsReference(value);
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitModuleSO, ModuleReference>.CreateValueCallback moduleFactory = value => new ModuleReference(value);
    private static readonly ConditionalWeakTable<CharacterAcquiredTraitDrawbackCapabilityDefinition, DrawbackReference>.CreateValueCallback drawbackFactory = value => new DrawbackReference(value);
    internal static IReadOnlyList<string> ValidateSettings(CharacterAcquiredTraitSettingsSO source) => settings.GetValue(source, settingsFactory).ValidateDefinition();
    internal static IReadOnlyList<string> ValidateModule(CharacterAcquiredTraitModuleSO source) => modules.GetValue(source, moduleFactory).ValidateDefinition();
    internal static IReadOnlyList<string> ValidateDrawback(CharacterAcquiredTraitDrawbackCapabilityDefinition source) => drawbacks.GetValue(source, drawbackFactory).ValidateDefinition();
    internal static IReadOnlyList<IGameplayEffectSource> Project(CharacterAcquiredTraitAggregateState state, CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO authority, IEnumerable<CharacterAcquiredTraitModuleSO> definitions) => ProjectionReference.Project(state, ledger, authority, definitions);
    private static Func<T, string> StringField<T>(string name)
    {
        FieldInfo field = typeof(T).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("B43 raw string field missing: " + name);
        var method = new DynamicMethod("B43_" + typeof(T).Name + "_" + name, typeof(string), new[] { typeof(T) }, typeof(DefinitionValidationB43Reference).Module, true);
        ILGenerator il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
        return (Func<T, string>)method.CreateDelegate(typeof(Func<T, string>));
    }
    private sealed class SettingsReference
    {
        private static readonly Func<CharacterAcquiredTraitSettingsSO, string> rawId = StringField<CharacterAcquiredTraitSettingsSO>("settingsId");
        private readonly CharacterAcquiredTraitSettingsSO source;
        internal SettingsReference(CharacterAcquiredTraitSettingsSO source) { this.source = source; }
        private string settingsId => rawId(source);
        private string SettingsId => source.SettingsId;
        private int maximumActiveTraits => source.MaximumActiveTraits;
        private IReadOnlyList<CharacterAcquiredTraitManifestationGateDefinition> ManifestationGates => source.ManifestationGates;
        private CharacterAcquiredTraitFormulaPolicyDefinition formulaPolicy => source.FormulaPolicy;
        private IReadOnlyList<CharacterAcquiredTraitDrawbackCapabilityDefinition> DrawbackCapabilities => source.DrawbackCapabilities;
    public IReadOnlyList<string> ValidateDefinition()
    {
        List<string> errors = new();
        if (SettingsId.Length == 0
            || !string.Equals(settingsId, SettingsId, StringComparison.Ordinal))
            errors.Add("Acquired-trait settings require a stable settings ID.");
        if (maximumActiveTraits <= 0)
            errors.Add("Acquired-trait settings require a positive active-trait limit.");
        if (ManifestationGates.Count == 0)
            errors.Add("Acquired-trait settings require at least one manifestation gate.");
        if (ManifestationGates.Any(value => value == null))
            errors.Add("Acquired-trait settings contain a null manifestation gate.");

        CharacterAcquiredTraitManifestationGateDefinition[] gates =
            ManifestationGates.Where(value => value != null).ToArray();
        if (gates.Any(value => value.MeaningfulRecordMilestone <= 0
            || value.Budget <= 0
            || !Enum.IsDefined(typeof(CharacterSkillRarity), value.Rarity)))
        {
            errors.Add(
                "Acquired-trait settings contain an invalid milestone, rarity, or budget.");
        }
        if (gates.Select(value => value.MeaningfulRecordMilestone)
            .Distinct().Count() != gates.Length)
        {
            errors.Add("Acquired-trait settings contain a duplicate manifestation gate.");
        }
        if (!gates.Select(value => value.MeaningfulRecordMilestone)
                .SequenceEqual(gates.Select(value => value.MeaningfulRecordMilestone)
                    .OrderBy(value => value)))
        {
            errors.Add(
                "Acquired-trait manifestation gates must be stored in ascending milestone order.");
        }
        if (formulaPolicy != null && formulaPolicy.formulaVersion >= 2)
        {
            if (DrawbackCapabilities.Count == 0
                || DrawbackCapabilities.Any(value => value == null))
            {
                errors.Add("Acquired-trait formula v2 requires non-null drawback capabilities.");
            }
            else
            {
                if (DrawbackCapabilities.Select(value => value.DrawbackId)
                    .Distinct(StringComparer.Ordinal).Count() != DrawbackCapabilities.Count)
                    errors.Add("Acquired-trait drawback capabilities contain duplicate IDs.");
                foreach (CharacterAcquiredTraitDrawbackCapabilityDefinition drawback
                         in DrawbackCapabilities)
                    errors.AddRange(DefinitionValidationB43Reference.ValidateDrawback(drawback));
            }
        }
        return errors;
    }
    }
    private sealed class ModuleReference
    {
        private static readonly Func<CharacterAcquiredTraitModuleSO, string> rawId = StringField<CharacterAcquiredTraitModuleSO>("moduleId"), rawCapability = StringField<CharacterAcquiredTraitModuleSO>("capabilityId");
        private readonly CharacterAcquiredTraitModuleSO source;
        internal ModuleReference(CharacterAcquiredTraitModuleSO source) { this.source = source; }
        private string moduleId => rawId(source);
        private string ModuleId => source.ModuleId;
        private string DisplayName => source.DisplayName;
        private string Description => source.Description;
        private int cost => source.Cost;
        private IReadOnlyList<CharacterNarrativeDomain> DomainAffinities => source.DomainAffinities;
        private IReadOnlyList<string> ConflictGroups => source.ConflictGroups;
        private IReadOnlyList<GameplayEffectBinding> Effects => source.Effects;
        private IReadOnlyList<string> DrawbackBindingIds => source.DrawbackBindingIds;
        private IReadOnlyList<CharacterAcquiredTraitSpecialReactionDefinition> SpecialReactions => source.SpecialReactions;
        private CharacterSkillCapabilityFormulaDefinition formula => source.Formula;
        private string capabilityId => rawCapability(source);
        private NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptor() => source.RequireFormulaDescriptor();
    public IReadOnlyList<string> ValidateDefinition()
    {
        List<string> errors = new();
        if (ModuleId.Length == 0
            || !string.Equals(moduleId, ModuleId, StringComparison.Ordinal))
            errors.Add("Acquired-trait module requires a stable module ID.");
        if (DisplayName.Length == 0)
            errors.Add($"Acquired-trait module '{ModuleId}' requires a display name.");
        if (Description.Length == 0)
            errors.Add($"Acquired-trait module '{ModuleId}' requires a description.");
        if (cost <= 0)
            errors.Add($"Acquired-trait module '{ModuleId}' requires a positive cost.");
        if (DomainAffinities.Count == 0
            || DomainAffinities.Any(value =>
                !Enum.IsDefined(typeof(CharacterNarrativeDomain), value))
            || DomainAffinities.Distinct().Count() != DomainAffinities.Count)
        {
            errors.Add(
                $"Acquired-trait module '{ModuleId}' has invalid or duplicate domain affinities.");
        }
        if (ConflictGroups.Any(value => string.IsNullOrWhiteSpace(value)
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            || ConflictGroups.Select(value => value?.Trim() ?? string.Empty)
                .Distinct(StringComparer.Ordinal).Count() != ConflictGroups.Count)
        {
            errors.Add(
                $"Acquired-trait module '{ModuleId}' has invalid or duplicate conflict groups.");
        }
        if (Effects.Count == 0 || Effects.Any(value => value == null))
        {
            errors.Add(
                $"Acquired-trait module '{ModuleId}' requires non-null gameplay effects.");
        }
        GameplayEffectSourceRef source = new(
            GameplayEffectSourceKind.AcquiredTrait,
            ModuleId);
        foreach (GameplayEffectBinding binding in Effects.Where(value => value != null))
        {
            if (!binding.IsValidFor(source, out string reason))
                errors.Add($"Acquired-trait module '{ModuleId}' {reason}.");
        }
        if (Effects.Where(value => value != null)
            .GroupBy(value => value.bindingId?.Trim() ?? string.Empty, StringComparer.Ordinal)
            .Any(group => group.Count() > 1))
        {
            errors.Add(
                $"Acquired-trait module '{ModuleId}' contains duplicate effect binding IDs.");
        }
        if (DrawbackBindingIds.Any(value => string.IsNullOrWhiteSpace(value)
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            || DrawbackBindingIds.Distinct(StringComparer.Ordinal).Count()
                != DrawbackBindingIds.Count
            || DrawbackBindingIds.Any(id => Effects.All(value => value == null
                || !string.Equals(value.bindingId, id, StringComparison.Ordinal))))
        {
            errors.Add($"Acquired-trait module '{ModuleId}' has invalid drawback binding IDs.");
        }
        if (Effects.Any(value => value != null
                && DrawbackBindingIds.Contains(value.bindingId, StringComparer.Ordinal)
                && value.condition == null))
        {
            errors.Add($"Acquired-trait module '{ModuleId}' drawback bindings must have an authored reachable condition.");
        }
        foreach (GameplayEffectBinding binding in Effects.Where(value => value != null
                     && DrawbackBindingIds.Contains(value.bindingId, StringComparer.Ordinal)))
        {
            if (!AcquiredTraitBurdenTargetCatalog.IsHarmful(
                    binding.definition, binding.value, out string reason))
                errors.Add($"Acquired-trait module '{ModuleId}' {reason}.");
        }
        if (SpecialReactions.Any(value => value == null)
            || SpecialReactions.Where(value => value != null)
                .GroupBy(value => value.ReactionId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1))
        {
            errors.Add(
                $"Acquired-trait module '{ModuleId}' has null or duplicate special reactions.");
        }
        foreach (CharacterAcquiredTraitSpecialReactionDefinition reaction
                 in SpecialReactions.Where(value => value != null))
            errors.AddRange(reaction.ValidateDefinition(ModuleId));
        if (formula != null || !string.IsNullOrWhiteSpace(capabilityId))
        {
            try { RequireFormulaDescriptor(); }
            catch (Exception exception) { errors.Add(exception.Message); }
        }
        return errors;
    }
    }
    private sealed class DrawbackReference
    {
        private readonly CharacterAcquiredTraitDrawbackCapabilityDefinition source;
        internal DrawbackReference(CharacterAcquiredTraitDrawbackCapabilityDefinition source) { this.source = source; }
        private string drawbackId => source.drawbackId;
        private string DrawbackId => source.DrawbackId;
        private string DisplayName => source.DisplayName;
        private string Description => source.Description;
        private int maximumCredit => source.maximumCredit;
        private IReadOnlyList<CharacterNarrativeDomain> DomainAffinities => source.DomainAffinities;
        private IReadOnlyList<string> ConflictGroups => source.ConflictGroups;
        private IReadOnlyList<GameplayEffectBinding> Effects => source.Effects;
        private NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptor() => source.RequireFormulaDescriptor();
    public IReadOnlyList<string> ValidateDefinition()
    {
        List<string> errors = new();
        if (DrawbackId.Length == 0
            || !string.Equals(drawbackId, DrawbackId, StringComparison.Ordinal))
            errors.Add("Acquired-trait drawback requires a stable canonical ID.");
        if (DisplayName.Length == 0 || Description.Length == 0)
            errors.Add($"Acquired-trait drawback '{DrawbackId}' requires display text.");
        if (maximumCredit <= 0)
            errors.Add($"Acquired-trait drawback '{DrawbackId}' requires positive maximum credit.");
        if (DomainAffinities.Count == 0
            || DomainAffinities.Any(value =>
                !Enum.IsDefined(typeof(CharacterNarrativeDomain), value))
            || DomainAffinities.Distinct().Count() != DomainAffinities.Count)
            errors.Add($"Acquired-trait drawback '{DrawbackId}' has invalid domain affinities.");
        if (ConflictGroups.Any(value => string.IsNullOrWhiteSpace(value)
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            || ConflictGroups.Distinct(StringComparer.Ordinal).Count()
                != ConflictGroups.Count)
            errors.Add($"Acquired-trait drawback '{DrawbackId}' has invalid conflict groups.");
        if (Effects.Count == 0 || Effects.Any(value => value == null))
            errors.Add($"Acquired-trait drawback '{DrawbackId}' requires gameplay effects.");
        GameplayEffectSourceRef source = new(
            GameplayEffectSourceKind.AcquiredTrait,
            DrawbackId.Length == 0 ? "invalid-drawback" : DrawbackId);
        foreach (GameplayEffectBinding binding in Effects.Where(value => value != null))
        {
            if (!binding.IsValidFor(source, out string reason))
                errors.Add($"Acquired-trait drawback '{DrawbackId}' {reason}.");
            else if (!AcquiredTraitBurdenTargetCatalog.IsHarmful(
                         binding.definition, binding.value, out reason))
                errors.Add($"Acquired-trait drawback '{DrawbackId}' {reason}.");
        }
        if (Effects.Where(value => value != null)
            .GroupBy(value => value.bindingId?.Trim() ?? string.Empty,
                StringComparer.Ordinal).Any(group => group.Count() > 1))
            errors.Add($"Acquired-trait drawback '{DrawbackId}' contains duplicate bindings.");
        try { RequireFormulaDescriptor(); }
        catch (Exception exception) { errors.Add(exception.Message); }
        return errors;
    }
    }
private static class StateReference
{
    private static readonly ProfilerMarker StructuralLedgerMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Structural.Ledger");
    private static readonly ProfilerMarker IdentitiesMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Structural.Identities");
    private static readonly ProfilerMarker MeaningfulIdsMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Structural.MeaningfulIds");
    private static readonly ProfilerMarker StructuralInstancesMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Structural.Instances");
    private static readonly ProfilerMarker StructuralPendingMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Structural.Pending");
    private static readonly ProfilerMarker PendingContextMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Pending.PublicContext");
    private static readonly ProfilerMarker EvidenceBindingsMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Pending.EvidenceBindings");
    private static readonly ProfilerMarker StructuralMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Structural");
    private static readonly ProfilerMarker SettingsMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Settings");
    private static readonly ProfilerMarker ModulesMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.ModuleDefinitions");
    private static readonly ProfilerMarker ExperienceMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Experience");
    private static readonly ProfilerMarker InstancesMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Instances");
    private static readonly ProfilerMarker CoexistenceMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Coexistence");
    private static readonly ProfilerMarker PendingMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.Pending");
    private static readonly ProfilerMarker PublicContextMarker = new(ProfilerCategory.Scripts, "AcquiredTrait.Validate.PublicContext");
    public static IReadOnlyList<CharacterAcquiredTraitValidationIssue>
        ValidatePersistentState(
            CharacterAcquiredTraitAggregateState state,
            CharacterNarrativeLedger ledger)
    {
        List<CharacterAcquiredTraitValidationIssue> issues = new();
        if (state == null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.MissingState,
                "Acquired-trait aggregate state is missing.");
            return issues;
        }
        if (state.formatVersion != CharacterAcquiredTraitAggregateState.LegacyFormatVersion
            && state.formatVersion
            != CharacterAcquiredTraitAggregateState.FormulaFormatVersion
            && state.formatVersion
            != CharacterAcquiredTraitAggregateState.CurrentFormatVersion)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.UnsupportedFormat,
                $"Acquired-trait aggregate format {state.formatVersion} is unsupported.");
        }
        if (state.revision < 0)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidRevision,
                "Acquired-trait aggregate revision is negative.");
        }
        CharacterAcquiredTraitRequestInvalidationState invalidation = state.lastRequestInvalidation;
        if (invalidation?.HasData == true && (!IsCanonicalRequired(invalidation.requestId)
            || !IsCanonicalRequired(invalidation.requestKey) || !IsCanonicalRequired(invalidation.reason)
            || invalidation.registeredRevision <= 0
            || invalidation.invalidatedRevision <= invalidation.registeredRevision
            || invalidation.invalidatedRevision > state.revision
            || (state.pendingRequests?.Any(value => value != null && value.requestId == invalidation.requestId) ?? false)))
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                "Acquired-trait request invalidation receipt is incoherent.");
        using (StructuralLedgerMarker.Auto())
            if (!CharacterAcquiredTraitMeaningfulLedgerValidator.TryValidate(
                    ledger,
                    out string ledgerFailure))
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidLedger,
                    ledgerFailure);
            }
        if (state.instances == null
            || state.processedMilestones == null
            || state.pendingRequests == null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.MissingState,
                "Acquired-trait aggregate contains a missing required collection.");
            return issues;
        }
        if (state.HasPersistentData && state.revision == 0)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidRevision,
                "Non-empty acquired-trait state requires a positive revision.");
        }
        if (state.instances.Any(value => value == null))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                "Acquired-trait instances contain a null entry.");
        }
        if (state.pendingRequests.Any(value => value == null))
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                "Acquired-trait pending requests contain a null entry.");
        }
        if (state.processedMilestones.Any(value => value <= 0)
            || state.processedMilestones.Distinct().Count()
                != state.processedMilestones.Count)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                "Processed acquired-trait milestones must be positive and unique.");
        }
        if (!state.processedMilestones.SequenceEqual(
                state.processedMilestones.OrderBy(value => value)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.NonCanonicalState,
                "Processed acquired-trait milestones are not in ascending order.");
        }

        CharacterAcquiredTraitInstanceState[] instances = state.instances
            .Where(value => value != null)
            .ToArray();
        CharacterAcquiredTraitPendingRequestState[] pending = state.pendingRequests
            .Where(value => value != null)
            .ToArray();
        using (IdentitiesMarker.Auto())
            ValidateUniqueIdentities(instances, pending, issues);

        HashSet<string> meaningfulFactIds;
        using (MeaningfulIdsMarker.Auto())
        {
            meaningfulFactIds = new(StringComparer.Ordinal);
            if (CharacterAcquiredTraitMeaningfulLedgerValidator.TryValidate(
                    ledger,
                    out _))
            {
                CharacterNarrativeFact[] meaningfulFacts = ledger.Facts
                    .Where(value => value != null && value.milestoneCount > 0)
                    .ToArray();
                var projectedFacts = meaningfulFacts.Select(value =>
                    (Fact: value, ProjectedId: CharacterAcquiredTraitEvidenceProjection.Project(value))).ToArray();
                meaningfulFactIds.UnionWith(projectedFacts.Select(value => value.ProjectedId));
                foreach (var legacyGroup in
                         projectedFacts.GroupBy(
                             value => value.Fact.factId?.Trim() ?? string.Empty,
                             StringComparer.Ordinal))
                {
                    if (legacyGroup.Key.Length > 0
                        && legacyGroup.Select(value => value.ProjectedId)
                            .Distinct(StringComparer.Ordinal)
                            .Count() == 1)
                    {
                        meaningfulFactIds.Add(legacyGroup.Key);
                    }
                }
            }
        }
        using (StructuralInstancesMarker.Auto())
            foreach (CharacterAcquiredTraitInstanceState instance in instances)
                ValidateInstance(state, instance, meaningfulFactIds, issues);
        using (StructuralPendingMarker.Auto())
            foreach (CharacterAcquiredTraitPendingRequestState request in pending)
                ValidatePendingRequest(state, request, meaningfulFactIds, issues);
        if (state.formatVersion == CharacterAcquiredTraitAggregateState.LegacyFormatVersion
            && (instances.Any(value => value.formulaVersion > 0)
                || pending.Any(value => value.formulaVersion > 0)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.UnsupportedFormat,
                "Legacy acquired-trait format 1 cannot contain formula-v1 mechanics.");
        }

        int[] instanceMilestones = instances
            .Select(value => value.manifestationMilestone)
            .ToArray();
        if (instanceMilestones.Distinct().Count() != instanceMilestones.Length)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                "More than one acquired trait originates from the same milestone.");
        }
        if (!state.processedMilestones.SequenceEqual(
                instanceMilestones.OrderBy(value => value)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                "Processed milestones must exactly match manifested acquired-trait instances.");
        }
        int[] pendingMilestones = pending
            .Select(value => value.manifestationMilestone)
            .ToArray();
        if (pendingMilestones.Distinct().Count() != pendingMilestones.Length)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                "More than one pending acquired-trait request targets the same milestone.");
        }
        if (pending.Length > 1)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                "Exactly one acquired-trait milestone request may be pending at a time.");
        }
        if (pendingMilestones.Intersect(state.processedMilestones).Any())
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                "A processed acquired-trait milestone still has a pending request.");
        }
        return issues;
    }

    public static IReadOnlyList<CharacterAcquiredTraitValidationIssue>
        ValidateWithDefinitions(
            CharacterAcquiredTraitAggregateState state,
            CharacterNarrativeLedger ledger,
            CharacterAcquiredTraitSettingsSO settings,
            IEnumerable<CharacterAcquiredTraitModuleSO> moduleDefinitions)
        => ValidateWithDefinitionsCore(state, ledger, settings, moduleDefinitions,
            ValidatePersistentState(state, ledger));

    internal static IReadOnlyList<CharacterAcquiredTraitValidationIssue>
        ValidateForEffectProjection(
            CharacterAcquiredTraitAggregateState state,
            CharacterNarrativeLedger ledger,
            CharacterAcquiredTraitSettingsSO settings,
            IEnumerable<CharacterAcquiredTraitModuleSO> moduleDefinitions,
            out CharacterAcquiredTraitModuleSO[] modules)
    {
        // Preserve the projection's structural-first failure contract, but do
        // not run the same frozen request/ledger validation a second time.
        IReadOnlyList<CharacterAcquiredTraitValidationIssue> structural;
        using (StructuralMarker.Auto())
            structural = ValidatePersistentState(state, ledger);
        modules = null;
        if (structural.Count > 0) return structural;
        modules = (moduleDefinitions ?? Array.Empty<CharacterAcquiredTraitModuleSO>())
            .ToArray();
        return ValidateWithDefinitionsCore(state, ledger, settings,
            modules, structural);
    }

    private static IReadOnlyList<CharacterAcquiredTraitValidationIssue>
        ValidateWithDefinitionsCore(
            CharacterAcquiredTraitAggregateState state,
            CharacterNarrativeLedger ledger,
            CharacterAcquiredTraitSettingsSO settings,
            IEnumerable<CharacterAcquiredTraitModuleSO> moduleDefinitions,
            IReadOnlyList<CharacterAcquiredTraitValidationIssue> structural)
    {
        List<CharacterAcquiredTraitValidationIssue> issues =
            structural.ToList();
        if (state == null)
            return issues;
        if (settings == null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.MissingSettings,
                "Acquired-trait validation requires authored settings authority.");
            return issues;
        }
        using (SettingsMarker.Auto())
            foreach (string error in DefinitionValidationB43Reference.ValidateSettings(settings))
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidSettings,
                    error);
            }

        CharacterAcquiredTraitModuleSO[] modules =
            (moduleDefinitions ?? Array.Empty<CharacterAcquiredTraitModuleSO>())
            .ToArray();
        if (modules.Any(value => value == null))
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidModuleDefinition,
                "Acquired-trait module definitions contain a null entry.");
        }
        CharacterAcquiredTraitModuleSO[] concreteModules = modules
            .Where(value => value != null)
            .ToArray();
        if (concreteModules.GroupBy(value => value.ModuleId, StringComparer.Ordinal)
            .Any(group => group.Count() > 1))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.DuplicateIdentity,
                "Acquired-trait module definitions contain a duplicate module ID.");
        }
        using (ModulesMarker.Auto())
            foreach (CharacterAcquiredTraitModuleSO module in concreteModules)
            {
                foreach (string error in DefinitionValidationB43Reference.ValidateModule(module))
                {
                    Add(issues,
                        CharacterAcquiredTraitValidationIssueCode.InvalidModuleDefinition,
                        error);
                }
            }
        Dictionary<string, CharacterAcquiredTraitModuleSO> modulesById =
            concreteModules
                .GroupBy(value => value.ModuleId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(),
                    StringComparer.Ordinal);

        CharacterAcquiredTraitInstanceState[] instances =
            (state.instances ?? new List<CharacterAcquiredTraitInstanceState>())
            .Where(value => value != null)
            .ToArray();
        CharacterAcquiredTraitPendingRequestState[] pending =
            (state.pendingRequests
                ?? new List<CharacterAcquiredTraitPendingRequestState>())
            .Where(value => value != null)
            .ToArray();
        int experienceScore = 0;
        bool validLedger;
        using (ExperienceMarker.Auto())
            validLedger = CharacterAcquiredTraitExperienceScore.TryCalculate(
                ledger,
                out experienceScore,
                out _);

        if (instances.Count(value => !value.erased) > settings.MaximumActiveTraits)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.ActiveCapacityExceeded,
                $"Active acquired-trait count exceeds settings limit "
                + $"{settings.MaximumActiveTraits}.");
        }
        using (InstancesMarker.Auto())
            foreach (CharacterAcquiredTraitInstanceState instance in instances)
            {
                ValidateManifestationAgainstDefinitions(
                    instance,
                    experienceScore,
                    validLedger,
                    ledger,
                    settings,
                    modulesById,
                    issues);
            }
        using (CoexistenceMarker.Auto())
            ValidateActiveCoexistence(instances, settings, modulesById, issues);
        using (PendingMarker.Auto())
            foreach (CharacterAcquiredTraitPendingRequestState request in pending)
            {
                if (request.publicContextVersion == 1)
                {
                    using (PublicContextMarker.Auto())
                        try
                        {
                            var material = request.RestorePublicContext();
                            CharacterAcquiredTraitManifestationRuntime.BuildProductionRequestIdentity(settings,
                                request.targetPersistentId, request.manifestationMilestone, request.evidenceFactIds,
                                material.SemanticHash, request.ownerBinding, request.registeredRevision - 1,
                                out string requestId, out string requestKey);
                            if (requestId != request.requestId || requestKey != request.requestKey)
                                throw new InvalidOperationException("Frozen public context does not match persisted request identity.");
                        }
                        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                        {
                            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest, exception.Message);
                        }
                }
                if (!settings.TryGetGate(request.manifestationMilestone, out _))
                {
                    Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                        $"Pending request '{request.requestId}' references unauthored "
                        + $"milestone {request.manifestationMilestone}.");
                }
                else if (validLedger
                    && experienceScore < request.manifestationMilestone)
                {
                    Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                        $"Pending request '{request.requestId}' milestone "
                        + $"{request.manifestationMilestone} exceeds validated meaningful "
                        + $"acquired-trait experience score {experienceScore}.");
                }
                if (request.HasUnresolvedModuleSelection)
                {
                    ValidatePendingModuleOffers(request, settings, modulesById, issues);
                }
                else
                {
                    ValidateFormulaV2CompositionAgainstDefinitions(
                        request.formulaVersion,
                        request.benefitModuleIds,
                        request.drawbackCapabilityIds,
                        request.evidenceFactIds,
                        request.formulaCapabilities,
                        request.effectOverrides,
                        request.positiveCost,
                        request.drawbackCredit,
                        request.narrativeBudget,
                        ledger,
                        settings,
                        modulesById,
                        issues,
                        $"Pending acquired-trait request '{request.requestId}'");
                }
            }
        if (validLedger && pending.Length == 1)
        {
            int nextEligibleMilestone = settings.ManifestationGates
                .Where(value => value != null
                    && value.MeaningfulRecordMilestone <= experienceScore
                    && !(state.processedMilestones ?? new List<int>()).Contains(
                        value.MeaningfulRecordMilestone))
                .Select(value => value.MeaningfulRecordMilestone)
                .OrderBy(value => value)
                .FirstOrDefault();
            if (pending[0].manifestationMilestone != nextEligibleMilestone)
            {
                Add(issues,
                    CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                    $"Pending request '{pending[0].requestId}' milestone "
                    + $"{pending[0].manifestationMilestone} is not the next eligible "
                    + $"unprocessed milestone {nextEligibleMilestone}.");
            }
        }
        return issues;
    }

    private static void ValidateInstance(
        CharacterAcquiredTraitAggregateState state,
        CharacterAcquiredTraitInstanceState instance,
        ISet<string> meaningfulFactIds,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        if (!IsCanonicalRequired(instance.instanceId)
            || (instance.formulaVersion == 0 && !IsCanonicalRequired(instance.combinationId))
            || (instance.formulaVersion > 0 && !string.IsNullOrEmpty(instance.combinationId))
            || !IsCanonicalRequired(instance.displayName)
            || !IsCanonicalRequired(instance.description)
            || !IsCanonicalRequired(instance.narrativeReason)
            || !IsCanonicalRequired(instance.originatingRequestId)
            || !IsCanonicalRequired(instance.originatingRequestKey)
            || !IsSha256(instance.candidatePacketHash)
            || !IsCanonicalRequired(instance.selectionAuditId)
            || instance.manifestationMilestone <= 0)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                $"Acquired-trait instance '{instance.instanceId}' has invalid identity, "
                + "narrative, request, audit, hash, or milestone data.");
        }
        if (instance.moduleIds == null
            || instance.evidenceFactIds == null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                $"Acquired-trait instance '{instance.instanceId}' has a missing collection.");
            return;
        }
        if (!IsCanonicalSortedUnique(instance.moduleIds)
            || instance.moduleIds.Count
                is < CharacterAcquiredTraitCombinationIdentity.MinimumModuleCount
                or > CharacterAcquiredTraitCombinationIdentity.MaximumModuleCount)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidCombination,
                $"Acquired-trait instance '{instance.instanceId}' has a non-canonical "
                + "one-to-three module combination.");
        }
        else if (instance.formulaVersion == 0)
        {
            string expected = CharacterAcquiredTraitCombinationIdentity.Build(
                instance.moduleIds);
            if (!string.Equals(
                    expected,
                    instance.combinationId,
                    StringComparison.Ordinal))
            {
                Add(issues,
                    CharacterAcquiredTraitValidationIssueCode.InvalidCombination,
                    $"Acquired-trait instance '{instance.instanceId}' combination ID "
                    + "does not match its canonical module IDs.");
            }
        }
        HashSet<string> exactEvidenceIds = ValidateExactEvidenceBindings(
            instance.evidenceBindings,
            instance.evidenceFactIds,
            issues,
            $"Acquired-trait instance '{instance.instanceId}'");
        if (instance.evidenceFactIds.Count == 0
            || !IsCanonicalSortedUnique(instance.evidenceFactIds)
            || instance.evidenceFactIds.Any(value =>
                !meaningfulFactIds.Contains(value)
                && !exactEvidenceIds.Contains(value)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidEvidence,
                $"Acquired-trait instance '{instance.instanceId}' contains invalid, "
                + "duplicate, non-meaningful, or non-canonical evidence fact IDs.");
        }
        ValidateFormulaCompositionIdentity(
            instance.formulaVersion,
            instance.moduleIds,
            instance.benefitModuleIds,
            instance.drawbackCapabilityIds,
            instance.drawbackId,
            instance.drawbackCredit,
            issues,
            $"Acquired-trait instance '{instance.instanceId}'");
        string authoritativeName = null;
        if (instance.presentationOrigin?.HasData == true)
        {
            try
            {
                var material = instance.presentationOrigin.RestorePublicContext(instance);
                authoritativeName = material.Entities.Single(value => value.EntityId == material.SubjectId).DisplayName;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance, exception.Message);
            }
        }
        ValidateFormulaEnvelope(
            instance.formulaVersion,
            instance.formulaCatalogSha256,
            instance.calculatedCost,
            instance.positiveCost,
            instance.drawbackCredit,
            instance.drawbackId,
            instance.narrativeBudget,
            instance.formulaCapabilities,
            instance.effectOverrides,
            instance.presentationId,
            instance.mechanicalDescription,
            instance.displayName,
            instance.narrativeFlavor,
            instance.formulaVersion == 0
                ? CharacterAcquiredTraitPresentationState.None
                : CharacterAcquiredTraitPresentationState.Ready,
            authoritativeName,
            issues,
            $"Acquired-trait instance '{instance.instanceId}'");
        if (instance.acceptedRevision <= 0
            || instance.acceptedRevision > state.revision)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidRevision,
                $"Acquired-trait instance '{instance.instanceId}' has invalid accepted revision.");
        }
        if (instance.erased)
        {
            if (!IsCanonicalRequired(instance.erasureAuditId)
                || instance.erasedAt < 0L)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                    $"Erased acquired-trait instance '{instance.instanceId}' has invalid "
                    + "erasure time or audit data.");
            }
            if (instance.erasedRevision <= instance.acceptedRevision
                || instance.erasedRevision > state.revision)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidRevision,
                    $"Erased acquired-trait instance '{instance.instanceId}' has invalid "
                    + "erasure revision data.");
            }
        }
        else if (!string.IsNullOrEmpty(instance.erasureAuditId)
            || instance.erasedAt
                != CharacterAcquiredTraitInstanceState.NotErasedAtAbsoluteHour
            || instance.erasedRevision != 0)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                $"Active acquired-trait instance '{instance.instanceId}' contains erasure data.");
        }
    }

    private static void ValidatePendingRequest(
        CharacterAcquiredTraitAggregateState state,
        CharacterAcquiredTraitPendingRequestState request,
        ISet<string> meaningfulFactIds,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        using (PendingContextMarker.Auto())
            try { request.RestorePublicContext(); }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest, exception.Message);
            }
        if (!IsCanonicalRequired(request.targetPersistentId)
            || !IsCanonicalRequired(request.requestId)
            || !IsCanonicalRequired(request.requestKey)
            || !IsSha256(request.candidatePacketHash)
            || !IsCanonicalRequired(request.submissionAuditId)
            || request.manifestationMilestone <= 0)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                $"Pending acquired-trait request '{request.requestId}' has invalid "
                + "target, identity, audit, hash, or milestone data.");
        }
        HashSet<string> exactEvidenceIds;
        using (EvidenceBindingsMarker.Auto())
            exactEvidenceIds = ValidateExactEvidenceBindings(
                request.evidenceBindings,
                request.evidenceFactIds,
                issues,
                $"Pending acquired-trait request '{request.requestId}'");
        if (request.evidenceFactIds == null
            || request.evidenceFactIds.Count == 0
            || !IsCanonicalSortedUnique(request.evidenceFactIds)
            || request.evidenceFactIds.Any(value =>
                !meaningfulFactIds.Contains(value)
                && !exactEvidenceIds.Contains(value)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidEvidence,
                $"Pending acquired-trait request '{request.requestId}' contains "
                + "invalid, duplicate, non-meaningful, or non-canonical evidence fact IDs.");
        }
        if (request.registeredRevision <= 0
            || request.registeredRevision > state.revision)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidRevision,
                $"Pending acquired-trait request '{request.requestId}' has invalid revision.");
        }
        if (request.HasUnresolvedModuleSelection)
        {
            bool validSelection = request.formulaVersion
                    >= CharacterAcquiredTraitFormulaGeneration.ModuleSelectionFormulaVersion
                && IsCanonicalRequired(request.formulaCatalogSha256)
                && request.formulaCatalogSha256.Length == 64
                && IsCanonicalRequired(request.moduleSelectionId)
                && request.moduleSelectionId.StartsWith("selection:trait:", StringComparison.Ordinal)
                && CharacterAcquiredTraitFormulaGeneration.HasValidModuleSelectionLocalFacts(request)
                && request.offeredBenefitModuleIds != null
                && request.offeredBenefitModuleIds.Count > 0
                && IsCanonicalSortedUnique(request.offeredBenefitModuleIds)
                && request.offeredDrawbackModuleIds != null
                && IsCanonicalSortedUnique(request.offeredDrawbackModuleIds)
                && !request.offeredBenefitModuleIds.Intersect(
                    request.offeredDrawbackModuleIds, StringComparer.Ordinal).Any()
                && request.moduleOffers != null
                && request.moduleOffers.Count == request.offeredBenefitModuleIds.Count
                    + request.offeredDrawbackModuleIds.Count
                && request.moduleOffers.All(value => value != null
                    && IsCanonicalRequired(value.moduleId)
                    && IsCanonicalRequired(value.semanticDescription)
                    && (value.polarity == NarrativeFormulaModulePolarity.Positive
                        ? request.offeredBenefitModuleIds.Contains(value.moduleId, StringComparer.Ordinal)
                        : value.polarity == NarrativeFormulaModulePolarity.Drawback
                            && request.offeredDrawbackModuleIds.Contains(value.moduleId, StringComparer.Ordinal)))
                && request.moduleOffers.Select(value => value.moduleId)
                    .Distinct(StringComparer.Ordinal).Count() == request.moduleOffers.Count
                && (request.benefitModuleIds?.Count ?? 0) == 0
                && (request.drawbackCapabilityIds?.Count ?? 0) == 0
                && (request.formulaCapabilities?.Count ?? 0) == 0
                && (request.effectOverrides?.Count ?? 0) == 0
                && request.calculatedCost == 0 && request.positiveCost == 0
                && request.drawbackCredit == 0 && string.IsNullOrEmpty(request.drawbackId)
                && request.narrativeBudget >= 0
                && string.IsNullOrEmpty(request.presentationId)
                && string.IsNullOrEmpty(request.mechanicalDescription);
            if (!validSelection)
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                    $"Pending acquired-trait request '{request.requestId}' has an invalid unresolved module offer.");
            return;
        }
        ValidateFormulaCompositionIdentity(
            request.formulaVersion,
            null,
            request.benefitModuleIds,
            request.drawbackCapabilityIds,
            request.drawbackId,
            request.drawbackCredit,
            issues,
            $"Pending acquired-trait request '{request.requestId}'");
        ValidateFormulaEnvelope(
            request.formulaVersion,
            request.formulaCatalogSha256,
            request.calculatedCost,
            request.positiveCost,
            request.drawbackCredit,
            request.drawbackId,
            request.narrativeBudget,
            request.formulaCapabilities,
            request.effectOverrides,
            request.presentationId,
            request.mechanicalDescription,
            string.Empty,
            string.Empty,
            request.presentationState,
            null,
            issues,
            $"Pending acquired-trait request '{request.requestId}'");
    }

    private static HashSet<string> ValidateExactEvidenceBindings(
        IReadOnlyList<GameplayOutcomeEvidenceBindingSnapshot> bindings,
        IReadOnlyList<string> evidenceFactIds,
        ICollection<CharacterAcquiredTraitValidationIssue> issues,
        string owner)
    {
        GameplayOutcomeEvidenceBindingSnapshot[] values = (bindings
                ?? Array.Empty<GameplayOutcomeEvidenceBindingSnapshot>())
            .ToArray();
        bool invalid = values.Any(value =>
                !GameplayOutcomeEvidenceBindingAuthority.TryValidate(value, out _))
            || values.Select(value => value.publicFactId)
                .Distinct(StringComparer.Ordinal).Count() != values.Length
            || values.Any(value => !(evidenceFactIds ?? Array.Empty<string>())
                .Contains(value.publicFactId, StringComparer.Ordinal));
        if (invalid)
        {
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidEvidence,
                owner + " has invalid exact gameplay-outcome evidence bindings.");
            return new HashSet<string>(StringComparer.Ordinal);
        }
        return values.Select(value => value.publicFactId)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static void ValidatePendingModuleOffers(
        CharacterAcquiredTraitPendingRequestState request,
        CharacterAcquiredTraitSettingsSO settings,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO> modulesById,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        HashSet<string> drawbackIds = settings.DrawbackCapabilities
            .Where(value => value != null).Select(value => value.DrawbackId)
            .ToHashSet(StringComparer.Ordinal);
        if (request.formulaVersion != settings.RequireFormulaPolicy().FormulaVersion
            || request.offeredBenefitModuleIds.Any(value => !modulesById.ContainsKey(value))
            || request.offeredDrawbackModuleIds.Any(value => !drawbackIds.Contains(value)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidPendingRequest,
                $"Pending acquired-trait request '{request.requestId}' references stale or unknown module offers.");
        }
    }

    private static void ValidateUniqueIdentities(
        IReadOnlyCollection<CharacterAcquiredTraitInstanceState> instances,
        IReadOnlyCollection<CharacterAcquiredTraitPendingRequestState> pending,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        if (instances.GroupBy(value => value.instanceId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || instances.GroupBy(value => value.selectionAuditId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || instances.GroupBy(value => value.originatingRequestId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || instances.GroupBy(value => value.originatingRequestKey, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || pending.GroupBy(value => value.requestId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || pending.GroupBy(value => value.requestKey, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || pending.GroupBy(value => value.submissionAuditId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.DuplicateIdentity,
                "Acquired-trait state contains duplicate instance, request, or audit identity.");
        }
        HashSet<string> completedRequests = instances
            .Select(value => value.originatingRequestId)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> completedRequestKeys = instances
            .Select(value => value.originatingRequestKey)
            .ToHashSet(StringComparer.Ordinal);
        if (pending.Any(value => completedRequests.Contains(value.requestId)
                || completedRequestKeys.Contains(value.requestKey)))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.DuplicateIdentity,
                "A completed acquired-trait request ID or key is still pending.");
        }
    }

    private static void ValidateManifestationAgainstDefinitions(
        CharacterAcquiredTraitInstanceState instance,
        int experienceScore,
        bool validLedger,
        CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO settings,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO> modulesById,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        if (instance.presentationOrigin?.HasData == true)
        {
            try
            {
                instance.presentationOrigin.RequireRequestIdentity(instance, settings);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance, exception.Message);
            }
        }
        if (!settings.TryGetGate(
                instance.manifestationMilestone,
                out CharacterAcquiredTraitManifestationGateDefinition gate))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                $"Acquired-trait instance '{instance.instanceId}' references unauthored "
                + $"milestone {instance.manifestationMilestone}.");
            return;
        }
        if (validLedger && experienceScore < instance.manifestationMilestone)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidMilestone,
                $"Acquired-trait instance '{instance.instanceId}' milestone "
                    + $"{instance.manifestationMilestone} exceeds validated meaningful "
                    + $"acquired-trait experience score {experienceScore}.");
        }
        CharacterAcquiredTraitModuleSO[] selected =
            (instance.moduleIds ?? new List<string>())
            .Where(modulesById.ContainsKey)
            .Select(moduleId => modulesById[moduleId])
            .ToArray();
        if (selected.Length != (instance.moduleIds?.Count ?? 0))
        {
            string missing = (instance.moduleIds ?? new List<string>())
                .FirstOrDefault(moduleId => !modulesById.ContainsKey(moduleId));
            Add(issues,
                CharacterAcquiredTraitValidationIssueCode.InvalidModuleDefinition,
                $"Acquired-trait instance '{instance.instanceId}' references unknown "
                + $"module '{missing ?? string.Empty}'.");
            return;
        }
        ValidateReactionStates(instance, selected, issues);
        ValidateFormulaV2CompositionAgainstDefinitions(
            instance.formulaVersion,
            instance.benefitModuleIds,
            instance.drawbackCapabilityIds,
            instance.evidenceFactIds,
            instance.formulaCapabilities,
            instance.effectOverrides,
            instance.positiveCost,
            instance.drawbackCredit,
            instance.narrativeBudget,
            ledger,
            settings,
            modulesById,
            issues,
            $"Acquired-trait instance '{instance.instanceId}'");
        if (validLedger)
        {
            HashSet<string> evidence = (instance.evidenceFactIds
                    ?? new List<string>())
                .ToHashSet(StringComparer.Ordinal);
            HashSet<CharacterNarrativeDomain> evidenceDomains = new();
            HashSet<string> originalEvidenceFactIds = new(StringComparer.Ordinal);
            foreach (string evidenceId in evidence)
            {
                if (CharacterAcquiredTraitEvidenceProjection.TryResolve(
                        ledger,
                        evidenceId,
                        out CharacterNarrativeFact[] facts,
                        out _))
                {
                    originalEvidenceFactIds.UnionWith(facts.Select(
                        value => value.factId?.Trim() ?? string.Empty));
                }
            }
            evidenceDomains.UnionWith(ledger.Facts
                .Where(value => value != null
                    && value.count > 0
                    && originalEvidenceFactIds.Contains(
                        value.factId?.Trim() ?? string.Empty))
                .Select(value => value.domain));
            foreach (GameplayOutcomeEvidenceBindingSnapshot binding in
                     instance.evidenceBindings
                     ?? new List<GameplayOutcomeEvidenceBindingSnapshot>())
            {
                if (binding == null
                    || !evidence.Contains(binding.publicFactId ?? string.Empty))
                    continue;
                foreach (string tag in binding.semanticTags
                             ?? new List<string>())
                {
                    string domainToken = tag?.Trim() ?? string.Empty;
                    const string domainPrefix = "domain:";
                    if (domainToken.StartsWith(
                            domainPrefix,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        domainToken = domainToken.Substring(
                            domainPrefix.Length);
                    }
                    if (Enum.TryParse(
                            domainToken,
                            ignoreCase: true,
                            out CharacterNarrativeDomain exactDomain)
                        && Enum.IsDefined(
                            typeof(CharacterNarrativeDomain),
                            exactDomain))
                    {
                        evidenceDomains.Add(exactDomain);
                    }
                }
            }
            string mismatchedModule = selected
                .Where(value => !value.DomainAffinities.Any(
                    evidenceDomains.Contains))
                .Select(value => value.ModuleId)
                .FirstOrDefault();
            if (mismatchedModule != null)
            {
                Add(issues,
                    CharacterAcquiredTraitValidationIssueCode.DomainMismatch,
                    $"Acquired-trait instance '{instance.instanceId}' module "
                    + $"'{mismatchedModule}' is outside its evidence domains.");
            }
        }
        long cost = selected.Sum(value => (long)value.Cost);
        if (cost > gate.Budget)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.BudgetExceeded,
                $"Acquired-trait instance '{instance.instanceId}' cost {cost} exceeds "
                + $"milestone {gate.MeaningfulRecordMilestone} budget {gate.Budget}.");
        }
        string duplicateConflict = selected
            .SelectMany(value => value.ConflictGroups
                .Select(group => group?.Trim() ?? string.Empty))
            .Where(value => value.Length > 0)
            .GroupBy(value => value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateConflict != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Acquired-trait instance '{instance.instanceId}' combines conflicting "
                + $"group '{duplicateConflict}'.");
        }
        string duplicateBinding = selected
            .SelectMany(value => value.Effects)
            .Where(value => value != null)
            .GroupBy(value => value.bindingId?.Trim() ?? string.Empty,
                StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateBinding != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Acquired-trait instance '{instance.instanceId}' combines duplicate "
                + $"effect binding ID '{duplicateBinding}'.");
        }
    }

    private static void ValidateReactionStates(
        CharacterAcquiredTraitInstanceState instance,
        IEnumerable<CharacterAcquiredTraitModuleSO> selectedModules,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        CharacterAcquiredTraitReactionState[] states = (instance.reactionStates
                ?? new List<CharacterAcquiredTraitReactionState>())
            .ToArray();
        if (states.Any(value => value == null))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                $"Acquired-trait instance '{instance.instanceId}' contains a null reaction state.");
            return;
        }
        string[] authoredIds = (selectedModules
                ?? Array.Empty<CharacterAcquiredTraitModuleSO>())
            .Where(value => value != null)
            .SelectMany(value => value.SpecialReactions)
            .Where(value => value != null)
            .Select(value => value.ReactionId)
            .ToArray();
        if (states.GroupBy(value => value.reactionId, StringComparer.Ordinal)
                .Any(group => group.Count() > 1)
            || states.Any(value => !IsCanonicalRequired(value.reactionId)
                || !authoredIds.Contains(value.reactionId, StringComparer.Ordinal)
                || value.lastTriggerAbsoluteDay < -1
                || value.triggersOnLastDay < 0
                || value.totalTriggerCount < 0
                || (value.lastTriggerAbsoluteDay < 0
                    && (value.triggersOnLastDay != 0
                        || value.totalTriggerCount != 0))
                || value.triggersOnLastDay > value.totalTriggerCount))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                $"Acquired-trait instance '{instance.instanceId}' contains invalid, duplicate, or unauthored reaction state.");
        }
    }

    private static void ValidateActiveCoexistence(
        IEnumerable<CharacterAcquiredTraitInstanceState> instances,
        CharacterAcquiredTraitSettingsSO settings,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO> modulesById,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        CharacterAcquiredTraitInstanceState[] active = instances
            .Where(value => value != null && !value.erased)
            .ToArray();
        string duplicateCombination = active
            .Where(value => value.formulaVersion == 0
                && !string.IsNullOrEmpty(value.combinationId))
            .GroupBy(value => value.combinationId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateCombination != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits repeat combination '{duplicateCombination}'.");
        }

        var selected = active
            .SelectMany(instance => (instance.moduleIds ?? new List<string>())
                .Where(modulesById.ContainsKey)
                .Select(moduleId => new
                {
                    instance.instanceId,
                    Module = modulesById[moduleId]
                }))
            .ToArray();
        string duplicateModule = selected
            .GroupBy(value => value.Module.ModuleId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateModule != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits repeat module '{duplicateModule}'.");
        }
        string duplicateConflict = selected
            .SelectMany(value => value.Module.ConflictGroups.Select(group => new
            {
                value.instanceId,
                Group = group
            }))
            .GroupBy(value => value.Group, StringComparer.Ordinal)
            .Where(group => group.Select(value => value.instanceId)
                .Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateConflict != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits conflict on group '{duplicateConflict}'.");
        }
        string duplicateBinding = selected
            .SelectMany(value => value.Module.Effects.Select(effect => new
            {
                value.instanceId,
                BindingId = effect.bindingId?.Trim() ?? string.Empty
            }))
            .GroupBy(value => value.BindingId, StringComparer.Ordinal)
            .Where(group => group.Select(value => value.instanceId)
                .Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateBinding != null)
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits conflict on effect binding '{duplicateBinding}'.");
        }

        Dictionary<string, CharacterAcquiredTraitDrawbackCapabilityDefinition> drawbacks =
            (settings?.DrawbackCapabilities
                ?? Array.Empty<CharacterAcquiredTraitDrawbackCapabilityDefinition>())
            .Where(value => value != null)
            .ToDictionary(value => value.DrawbackId, StringComparer.Ordinal);
        var selectedDrawbacks = active.SelectMany(instance =>
                (instance.drawbackCapabilityIds ?? new List<string>())
                .Where(drawbacks.ContainsKey)
                .Select(drawbackId => new
                {
                    instance.instanceId,
                    Drawback = drawbacks[drawbackId]
                }))
            .ToArray();
        string duplicateDrawback = selectedDrawbacks
            .GroupBy(value => value.Drawback.DrawbackId, StringComparer.Ordinal)
            .Where(group => group.Select(value => value.instanceId)
                .Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (duplicateDrawback != null)
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits repeat drawback '{duplicateDrawback}'.");
        string drawbackConflict = selectedDrawbacks
            .SelectMany(value => value.Drawback.ConflictGroups.Select(group => new
            {
                value.instanceId,
                Group = group
            }))
            .GroupBy(value => value.Group, StringComparer.Ordinal)
            .Where(group => group.Select(value => value.instanceId)
                .Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => group.Key)
            .FirstOrDefault();
        if (drawbackConflict != null)
            Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                $"Active acquired traits conflict on drawback group '{drawbackConflict}'.");
    }

    private static void ValidateFormulaV2CompositionAgainstDefinitions(
        int formulaVersion,
        IReadOnlyList<string> benefitModuleIds,
        IReadOnlyList<string> drawbackCapabilityIds,
        IReadOnlyList<string> evidenceFactIds,
        IReadOnlyCollection<CharacterAcquiredTraitFormulaCapabilityEnvelope> capabilities,
        IReadOnlyCollection<CharacterAcquiredTraitEffectOverride> overrides,
        int positiveCost,
        int drawbackCredit,
        int narrativeBudget,
        CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO settings,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO> modulesById,
        ICollection<CharacterAcquiredTraitValidationIssue> issues,
        string label)
    {
        if (formulaVersion < 2) return;
        string benefitId = benefitModuleIds?.SingleOrDefault();
        if (benefitId == null || !modulesById.TryGetValue(
                benefitId, out CharacterAcquiredTraitModuleSO benefit))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidModuleDefinition,
                label + " references an unknown formula v2 benefit module.");
            return;
        }
        Dictionary<string, CharacterAcquiredTraitDrawbackCapabilityDefinition> drawbacks =
            settings.DrawbackCapabilities.Where(value => value != null)
                .ToDictionary(value => value.DrawbackId, StringComparer.Ordinal);
        CharacterAcquiredTraitDrawbackCapabilityDefinition drawback = null;
        if ((drawbackCapabilityIds?.Count ?? 0) == 1
            && !drawbacks.TryGetValue(drawbackCapabilityIds[0], out drawback))
        {
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidModuleDefinition,
                label + " references an unknown formula v2 drawback capability.");
            return;
        }
        if (drawback != null)
        {
            CharacterNarrativeFact[] selectedFacts = (ledger?.Facts
                    ?? Array.Empty<CharacterNarrativeFact>())
                .Where(value => value != null
                    && (evidenceFactIds ?? Array.Empty<string>()).Contains(
                        CharacterAcquiredTraitEvidenceProjection.Project(value),
                        StringComparer.Ordinal))
                .ToArray();
            if (!selectedFacts.Any(value => drawback.DomainAffinities.Contains(value.domain)
                    && NarrativeFormulaNegativeEvidence.Matches(value.outcome, value.factId)))
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidEvidence,
                    label + " has no domain-compatible negative evidence for its drawback.");
            if (benefit.ConflictGroups.Intersect(
                    drawback.ConflictGroups, StringComparer.Ordinal).Any())
                Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                    label + " combines conflicting benefit and drawback groups.");
            if (benefit.Effects.Where(value => value != null
                    && !benefit.DrawbackBindingIds.Contains(value.bindingId,
                        StringComparer.Ordinal))
                .Any(left => drawback.Effects.Any(right => right != null
                    && left.definition != null && right.definition != null
                    && string.Equals(left.definition.TargetId,
                        right.definition.TargetId, StringComparison.Ordinal)
                    && string.Equals(left.condition?.ConditionId ?? string.Empty,
                        right.condition?.ConditionId ?? string.Empty,
                        StringComparison.Ordinal))))
                Add(issues, CharacterAcquiredTraitValidationIssueCode.Conflict,
                    label + " directly cancels its benefit with a drawback on the same target and condition.");
        }
        HashSet<string> expectedCapabilityIds = new(StringComparer.Ordinal);
        NarrativeFormulaCapabilityDescriptor benefitDescriptor = benefit.RequireFormulaDescriptor();
        expectedCapabilityIds.Add(benefitDescriptor.CapabilityId);
        NarrativeFormulaCapabilityDescriptor drawbackDescriptor = null;
        if (drawback != null)
        {
            drawbackDescriptor = drawback.RequireFormulaDescriptor();
            expectedCapabilityIds.Add(drawbackDescriptor.CapabilityId);
        }
        HashSet<string> actualCapabilityIds = (capabilities
                ?? Array.Empty<CharacterAcquiredTraitFormulaCapabilityEnvelope>())
            .Where(value => value != null)
            .Select(value => value.capabilityId)
            .ToHashSet(StringComparer.Ordinal);
        if (!expectedCapabilityIds.SetEquals(actualCapabilityIds))
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                label + " formula capability envelopes do not match its frozen composition.");
        else
        {
            try
            {
                CharacterAcquiredTraitFormulaCapabilityEnvelope benefitEnvelope =
                    capabilities.Single(value => string.Equals(value.capabilityId,
                        benefitDescriptor.CapabilityId,
                        StringComparison.Ordinal));
                NarrativeFormulaCapabilityAllocation benefitAllocation =
                    ToAllocation(benefitDescriptor, benefitEnvelope);
                int expectedPositiveCost = NarrativeFormulaCore.CalculateCost(
                    new[] { benefitAllocation },
                    settings.FormulaPolicy.RequireGenerationContext());
                if (expectedPositiveCost != positiveCost)
                    Add(issues, CharacterAcquiredTraitValidationIssueCode.BudgetExceeded,
                        label + " positive cost does not match its frozen benefit formula.");
                if (drawback != null)
                {
                    CharacterAcquiredTraitFormulaCapabilityEnvelope drawbackEnvelope =
                        capabilities.Single(value => string.Equals(value.capabilityId,
                            drawbackDescriptor.CapabilityId,
                            StringComparison.Ordinal));
                    NarrativeFormulaCapabilityAllocation drawbackAllocation =
                        ToAllocation(drawbackDescriptor, drawbackEnvelope);
                    int requestedCredit = NarrativeFormulaCore.CalculateCost(
                        new[] { drawbackAllocation },
                        new NarrativeFormulaGenerationCostContext(0, false, 1));
                    NarrativeFormulaDrawbackResolution resolution = settings.FormulaPolicy
                        .RequireDrawbackPolicy().Resolve(
                            narrativeBudget,
                            new NarrativeFormulaDrawbackOption(
                                drawback.DrawbackId,
                                requestedCredit,
                                NarrativeFormulaDrawbackSelectionKind.Automatic,
                                reachable: true,
                                mandatory: true,
                                separatelyRemovable: false,
                                cancelsSelectedBenefit: false,
                                hasNegativeNarrativeEvidence: true));
                    if (requestedCredit <= 0
                        || requestedCredit > drawback.MaximumCredit
                        || resolution.AcceptedCredit != drawbackCredit)
                        Add(issues, CharacterAcquiredTraitValidationIssueCode.BudgetExceeded,
                            label + " drawback severity or credit does not match its formula policy.");
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or ArgumentException or OverflowException)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                    label + " has invalid formula allocations: " + exception.Message);
            }
        }

        HashSet<string> expectedBindings = benefit.Effects.Where(value => value != null
                && !benefit.DrawbackBindingIds.Contains(value.bindingId,
                    StringComparer.Ordinal))
            .Select(value => value.bindingId)
            .Concat(drawback?.Effects.Where(value => value != null)
                .Select(value => value.bindingId) ?? Array.Empty<string>())
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> actualBindings = (overrides
                ?? Array.Empty<CharacterAcquiredTraitEffectOverride>())
            .Where(value => value != null)
            .Select(value => value.bindingId)
            .ToHashSet(StringComparer.Ordinal);
        if (!expectedBindings.SetEquals(actualBindings))
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                label + " effect overrides do not match its frozen composition.");
        else if (expectedCapabilityIds.SetEquals(actualCapabilityIds))
        {
            try
            {
                Dictionary<string, CharacterAcquiredTraitEffectOverride> actual =
                    overrides.ToDictionary(value => value.bindingId,
                        StringComparer.Ordinal);
                CharacterAcquiredTraitFormulaCapabilityEnvelope benefitEnvelope =
                    capabilities.Single(value => string.Equals(
                        value.capabilityId,
                        benefitDescriptor.CapabilityId,
                        StringComparison.Ordinal));
                float benefitScale = ResolveMagnitude(
                    benefitDescriptor, benefitEnvelope);
                foreach (GameplayEffectBinding binding in benefit.Effects.Where(value =>
                             value != null && !benefit.DrawbackBindingIds.Contains(
                                 value.bindingId, StringComparer.Ordinal)))
                    RequireScaledOverride(binding, benefitScale, actual, label, issues);
                if (drawback != null)
                {
                    CharacterAcquiredTraitFormulaCapabilityEnvelope drawbackEnvelope =
                        capabilities.Single(value => string.Equals(
                            value.capabilityId,
                            drawbackDescriptor.CapabilityId,
                            StringComparison.Ordinal));
                    float drawbackScale = ResolveMagnitude(
                        drawbackDescriptor, drawbackEnvelope);
                    foreach (GameplayEffectBinding binding in drawback.Effects.Where(
                                 value => value != null))
                        RequireScaledOverride(binding, drawbackScale, actual, label, issues);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or ArgumentException or OverflowException)
            {
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                    label + " has invalid formula effect values: " + exception.Message);
            }
        }
    }

    private static NarrativeFormulaCapabilityAllocation ToAllocation(
        NarrativeFormulaCapabilityDescriptor descriptor,
        CharacterAcquiredTraitFormulaCapabilityEnvelope envelope) => new(
        descriptor,
        envelope.parameters.Select(value => new NarrativeFormulaParameterValue(
            value.parameterId, value.units)));

    private static float ResolveMagnitude(
        NarrativeFormulaCapabilityDescriptor descriptor,
        CharacterAcquiredTraitFormulaCapabilityEnvelope envelope)
    {
        CharacterAcquiredTraitFormulaParameter magnitude = envelope.parameters.Single(
            value => string.Equals(value.parameterId,
                NarrativeFormulaParameterIds.Magnitude, StringComparison.Ordinal));
        return (float)descriptor.RequireRange(NarrativeFormulaParameterIds.Magnitude)
            .ToDecimal(magnitude.units);
    }

    private static void RequireScaledOverride(
        GameplayEffectBinding binding,
        float potencyScale,
        IReadOnlyDictionary<string, CharacterAcquiredTraitEffectOverride> overrides,
        string label,
        ICollection<CharacterAcquiredTraitValidationIssue> issues)
    {
        double expected = binding.definition.Operation == GameplayEffectOperation.Multiply
            ? 1d + (binding.value - 1d) * potencyScale
            : binding.value * potencyScale;
        float actual = overrides[binding.bindingId].value;
        double tolerance = Math.Max(1e-6d, Math.Abs(expected) * 1e-6d);
        if (double.IsNaN(expected) || double.IsInfinity(expected)
            || Math.Abs(expected - actual) > tolerance)
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                label + $" effect override '{binding.bindingId}' does not match its formula value.");
    }

    private static bool IsCanonicalSortedUnique(IReadOnlyList<string> values)
    {
        if (values == null || values.Any(value => !IsCanonicalRequired(value)))
            return false;
        return values.Distinct(StringComparer.Ordinal).Count() == values.Count
            && values.SequenceEqual(values.OrderBy(value => value,
                StringComparer.Ordinal));
    }

    private static void ValidateFormulaCompositionIdentity(
        int formulaVersion,
        IReadOnlyList<string> compatibilityModuleIds,
        IReadOnlyList<string> benefitModuleIds,
        IReadOnlyList<string> drawbackCapabilityIds,
        string drawbackId,
        int drawbackCredit,
        ICollection<CharacterAcquiredTraitValidationIssue> issues,
        string label)
    {
        if (formulaVersion < 2)
        {
            if ((benefitModuleIds?.Count ?? 0) != 0
                || (drawbackCapabilityIds?.Count ?? 0) != 0)
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                    label + " mixes formula v2 composition IDs with an older version.");
            return;
        }
        bool validBenefit = benefitModuleIds != null
            && benefitModuleIds.Count == 1
            && IsCanonicalSortedUnique(benefitModuleIds);
        bool validDrawback = drawbackCapabilityIds != null
            && drawbackCapabilityIds.Count <= 1
            && IsCanonicalSortedUnique(drawbackCapabilityIds)
            && (drawbackCapabilityIds.Count == 0
                ? drawbackCredit == 0 && string.IsNullOrEmpty(drawbackId)
                : drawbackCredit > 0 && string.Equals(
                    drawbackCapabilityIds[0], drawbackId,
                    StringComparison.Ordinal));
        bool validCompatibility = compatibilityModuleIds == null
            || (validBenefit && compatibilityModuleIds.SequenceEqual(
                benefitModuleIds, StringComparer.Ordinal));
        if (!validBenefit || !validDrawback || !validCompatibility)
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                label + " has invalid formula v2 benefit/drawback composition IDs.");
    }

    private static void ValidateFormulaEnvelope(
        int formulaVersion,
        string catalogSha256,
        int calculatedCost,
        int positiveCost,
        int drawbackCredit,
        string drawbackId,
        int narrativeBudget,
        IReadOnlyCollection<CharacterAcquiredTraitFormulaCapabilityEnvelope> capabilities,
        IReadOnlyCollection<CharacterAcquiredTraitEffectOverride> overrides,
        string presentationId,
        string mechanicalDescription,
        string displayName,
        string narrativeFlavor,
        CharacterAcquiredTraitPresentationState presentationState,
        string authoritativeName,
        ICollection<CharacterAcquiredTraitValidationIssue> issues,
        string label)
    {
        if (formulaVersion == 0)
        {
            if (!string.IsNullOrEmpty(catalogSha256)
                || calculatedCost != 0
                || positiveCost != 0
                || drawbackCredit != 0
                || !string.IsNullOrEmpty(drawbackId)
                || narrativeBudget != 0
                || (capabilities?.Count ?? 0) != 0
                || (overrides?.Count ?? 0) != 0
                || !string.IsNullOrEmpty(presentationId)
                || presentationState != CharacterAcquiredTraitPresentationState.None)
                Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                    label + " mixes legacy formulaVersion=0 data with v1 fields.");
            return;
        }
        bool hasCanonicalHash = catalogSha256?.Length == 64
            && catalogSha256.All(character => Uri.IsHexDigit(character))
            && string.Equals(catalogSha256, catalogSha256.ToLowerInvariant(), StringComparison.Ordinal);
        bool validPendingState = presentationState == CharacterAcquiredTraitPresentationState.PresentationPending
            || presentationState == CharacterAcquiredTraitPresentationState.AwaitingNarrativeRetry;
        bool validDrawback = drawbackCredit == 0
            ? string.IsNullOrEmpty(drawbackId) || IsCanonicalRequired(drawbackId)
            : IsCanonicalRequired(drawbackId);
        if (formulaVersion < 1 || !hasCanonicalHash || calculatedCost < 0
            || positiveCost < 0 || drawbackCredit < 0
            || calculatedCost != positiveCost - drawbackCredit
            || narrativeBudget < 0 || calculatedCost > narrativeBudget
            || !validDrawback
            || capabilities == null || capabilities.Count == 0
            || capabilities.Any(value => value == null
                || !IsCanonicalRequired(value.capabilityId)
                || !string.Equals(value.formatterId, value.capabilityId, StringComparison.Ordinal)
                || !string.Equals(value.applicatorId, value.capabilityId, StringComparison.Ordinal)
                || value.parameters == null
                || value.parameters.Count != NarrativeFormulaParameterIds.Required.Count
                || value.parameters.Any(parameter => parameter == null
                    || !IsCanonicalRequired(parameter.parameterId))
                || value.parameters.Select(parameter => parameter.parameterId)
                    .Distinct(StringComparer.Ordinal).Count() != NarrativeFormulaParameterIds.Required.Count)
            || overrides == null || overrides.Count == 0
            || overrides.Any(value => value == null || !IsCanonicalRequired(value.bindingId)
                || float.IsNaN(value.value) || float.IsInfinity(value.value))
            || overrides.Select(value => value.bindingId).Distinct(StringComparer.Ordinal).Count()
                != overrides.Count
            || !IsCanonicalRequired(presentationId)
            || !presentationId.StartsWith("presentation:trait:", StringComparison.Ordinal)
            || !IsCanonicalRequired(mechanicalDescription)
            || (presentationState != CharacterAcquiredTraitPresentationState.Ready
                && !validPendingState)
            || (presentationState == CharacterAcquiredTraitPresentationState.Ready
                && (!IsCanonicalRequired(displayName)
                    || !IsCanonicalRequired(narrativeFlavor)
                    || displayName.Length > 32 || narrativeFlavor.Length > 180
                    || CharacterSkillPresentationText.ContainsMechanicalNumber(
                        displayName, authoritativeName, asciiFullwidthOnly: true)
                    || CharacterSkillPresentationText.ContainsMechanicalNumber(
                        narrativeFlavor, authoritativeName, asciiFullwidthOnly: true))))
            Add(issues, CharacterAcquiredTraitValidationIssueCode.InvalidInstance,
                label + " has an invalid formula envelope or presentation state.");
    }

    private static bool IsCanonicalRequired(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static bool ContainsMechanicalNumber(string value) =>
        (value ?? string.Empty).Any(character => character is >= '0' and <= '9'
            or >= '０' and <= '９' or '%' or '％');

    private static bool IsSha256(string value)
    {
        const string prefix = "sha256:";
        if (value == null
            || !value.StartsWith(prefix, StringComparison.Ordinal)
            || value.Length != prefix.Length + 64)
        {
            return false;
        }
        return value.Skip(prefix.Length).All(character =>
            character is >= '0' and <= '9'
            || character is >= 'a' and <= 'f');
    }

    private static void Add(
        ICollection<CharacterAcquiredTraitValidationIssue> issues,
        CharacterAcquiredTraitValidationIssueCode code,
        string message) => issues.Add(
        new CharacterAcquiredTraitValidationIssue(code, message));
}

private static class ProjectionReference
{
    private sealed class AcquiredTraitEffectSource : IGameplayEffectSource
    {
        public AcquiredTraitEffectSource(
            string instanceId,
            IReadOnlyList<GameplayEffectBinding> effects)
        {
            SourceRef = new GameplayEffectSourceRef(
                GameplayEffectSourceKind.AcquiredTrait,
                instanceId);
            Effects = effects ?? throw new ArgumentNullException(nameof(effects));
        }

        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }

    public static IReadOnlyList<IGameplayEffectSource> Project(
        CharacterAcquiredTraitAggregateState state,
        CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO settings,
        IEnumerable<CharacterAcquiredTraitModuleSO> moduleDefinitions)
    {
        if (IsCanonicalEmptyState(state))
        {
            return Array.Empty<IGameplayEffectSource>();
        }

        IReadOnlyList<CharacterAcquiredTraitValidationIssue> validation =
            StateReference.ValidateForEffectProjection(
                state,
                ledger,
                settings,
                moduleDefinitions,
                out CharacterAcquiredTraitModuleSO[] modules);
        if (validation.Count > 0)
            throw InvalidState(validation);

        Dictionary<string, CharacterAcquiredTraitModuleSO> modulesById = modules
            .Where(value => value != null)
            .ToDictionary(value => value.ModuleId, StringComparer.Ordinal);
        return state.CaptureActiveInstances()
            .Select(instance => (IGameplayEffectSource)new AcquiredTraitEffectSource(
                instance.EffectSourceId,
                ResolveEffects(instance, settings, modulesById)))
            .OrderBy(source => source.SourceRef.SourceId, StringComparer.Ordinal)
            .ToArray();
    }

    internal static bool IsCanonicalEmptyState(CharacterAcquiredTraitAggregateState state) =>
        state != null && !state.HasPersistentData
        && state.formatVersion == CharacterAcquiredTraitAggregateState.CurrentFormatVersion
        && state.instances != null && state.processedMilestones != null && state.pendingRequests != null;

    private static IReadOnlyList<GameplayEffectBinding> ResolveEffects(
        CharacterAcquiredTraitInstanceState instance,
        CharacterAcquiredTraitSettingsSO settings,
        IReadOnlyDictionary<string, CharacterAcquiredTraitModuleSO> modulesById)
    {
        IEnumerable<GameplayEffectBinding> authoredSource;
        if (instance.formulaVersion >= 2)
        {
            IEnumerable<GameplayEffectBinding> benefits =
                (instance.benefitModuleIds ?? new List<string>())
                .SelectMany(moduleId => modulesById[moduleId].Effects.Where(binding =>
                    binding != null && !modulesById[moduleId].DrawbackBindingIds.Contains(
                        binding.bindingId, StringComparer.Ordinal)));
            Dictionary<string, CharacterAcquiredTraitDrawbackCapabilityDefinition> drawbacks =
                (settings?.DrawbackCapabilities
                    ?? Array.Empty<CharacterAcquiredTraitDrawbackCapabilityDefinition>())
                .Where(value => value != null)
                .ToDictionary(value => value.DrawbackId, StringComparer.Ordinal);
            IEnumerable<GameplayEffectBinding> costs =
                (instance.drawbackCapabilityIds ?? new List<string>())
                .SelectMany(drawbackId => drawbacks[drawbackId].Effects);
            authoredSource = benefits.Concat(costs);
        }
        else
        {
            authoredSource = (instance.moduleIds ?? new List<string>())
                .SelectMany(moduleId => modulesById[moduleId].Effects);
        }
        GameplayEffectBinding[] authored = authoredSource
            .Where(binding => binding != null)
            .OrderBy(binding => binding.bindingId, StringComparer.Ordinal)
            .ToArray();
        if (instance.formulaVersion == 0)
            return authored;

        Dictionary<string, CharacterAcquiredTraitEffectOverride> overrides =
            (instance.effectOverrides ?? new List<CharacterAcquiredTraitEffectOverride>())
            .ToDictionary(value => value.bindingId, value => value, StringComparer.Ordinal);
        return authored.Select(binding =>
        {
            if (!overrides.TryGetValue(binding.bindingId, out CharacterAcquiredTraitEffectOverride value))
                throw new InvalidOperationException(
                    $"Formula acquired trait '{instance.instanceId}' omits override for '{binding.bindingId}'.");
            return new GameplayEffectBinding
            {
                bindingId = binding.bindingId,
                definition = binding.definition,
                condition = binding.condition,
                value = value.value
            };
        }).ToArray();
    }

    private static InvalidOperationException InvalidState(
        IEnumerable<CharacterAcquiredTraitValidationIssue> issues) =>
        new("Acquired-trait effect projection rejected invalid state: "
            + string.Join(" | ", issues.Select(value => value.ToString())));
}

}
#endif
