#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
internal sealed class SkillDrawbackB51Reference
{
    public string drawbackId = string.Empty;
    public string capabilityId = string.Empty;
    public string displayName = string.Empty;
    [TextArea] public string description = string.Empty;
    public CharacterSkillDrawbackApplicationKind applicationKind;
    [Tooltip("Required only for EquippedStat. The runtime stores the resolved value, while this asset remains the semantic authority.")]
    public GameplayEffectDefinitionSO effectDefinition;
    [Min(0.001f)] public float statDeltaPerCredit = 0.03f;
    public List<CharacterSkillKind> allowedKinds = new List<CharacterSkillKind>();
    public List<CharacterSkillTrigger> allowedTriggers = new List<CharacterSkillTrigger>();
    public List<CharacterNarrativeDomain> domainAffinities = new List<CharacterNarrativeDomain>();
    [Min(1)] public int maximumCredit = 1;
    public CharacterSkillCapabilityFormulaDefinition formula;

    public string DrawbackId => drawbackId?.Trim() ?? string.Empty;
    public string CapabilityId => capabilityId?.Trim() ?? string.Empty;
    public string DisplayName => displayName?.Trim() ?? string.Empty;
    public string Description => description?.Trim() ?? string.Empty;
    public int MaximumCredit => maximumCredit;

    public bool Allows(
        CharacterSkillKind kind,
        CharacterSkillTrigger trigger,
        IEnumerable<CharacterNarrativeFact> negativeFacts)
    {
        return AppliesTo(kind, trigger)
            && (negativeFacts ?? Array.Empty<CharacterNarrativeFact>()).Any(fact =>
                fact != null && (domainAffinities?.Contains(fact.domain) ?? false));
    }

    public bool AppliesTo(CharacterSkillKind kind, CharacterSkillTrigger trigger) =>
        (allowedKinds?.Contains(kind) ?? false)
        && (allowedTriggers?.Contains(trigger) ?? false);

    public NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptor()
    {
        if (DrawbackId.Length == 0
            || CapabilityId.Length == 0
            || formula == null)
        {
            throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' has no complete formula descriptor.");
        }
        NarrativeFormulaCapabilityDescriptor descriptor = formula.ToRuntime(CapabilityId);
        if (!string.Equals(descriptor.FormatterId, CapabilityId, StringComparison.Ordinal)
            || !string.Equals(descriptor.ApplicatorId, CapabilityId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' formatter/applicator must equal its capability ID.");
        }
        return descriptor;
    }

    public string BuildResolvedDrawbackId(int amount)
    {
        if (amount < 1 || amount > MaximumCredit)
            throw new ArgumentOutOfRangeException(nameof(amount));
        return applicationKind switch
        {
            CharacterSkillDrawbackApplicationKind.WorkCooldownDays =>
                "character-skill:work-cooldown:+" + amount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture) + "d",
            CharacterSkillDrawbackApplicationKind.CombatCooldownTurns =>
                "character-skill:cooldown:+" + amount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            CharacterSkillDrawbackApplicationKind.EquippedStat =>
                DrawbackId + ":+" + amount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' has an unknown application kind.")
        };
    }

    public float BuildResolvedStatValue(int amount)
    {
        if (applicationKind != CharacterSkillDrawbackApplicationKind.EquippedStat
            || effectDefinition == null)
            throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' is not a stat burden.");
        if (amount < 1 || amount > MaximumCredit)
            throw new ArgumentOutOfRangeException(nameof(amount));
        if (!AcquiredTraitBurdenTargetCatalog.TryGet(
                effectDefinition.TargetId,
                out AcquiredTraitBurdenTargetDefinition target))
            throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' uses an unregistered runtime stat.");
        float delta = statDeltaPerCredit * amount;
        return effectDefinition.Operation switch
        {
            GameplayEffectOperation.Multiply => target.HigherIsHarmful
                ? 1f + delta : 1f - delta,
            GameplayEffectOperation.AddFlat or GameplayEffectOperation.AddPercent =>
                target.HigherIsHarmful ? delta : -delta,
            _ => throw new InvalidOperationException(
                $"CharacterSkill drawback '{DrawbackId}' uses an unsupported stat operation.")
        };
    }

    public IReadOnlyList<string> ValidateDefinition()
    {
        List<string> errors = new List<string>();
        if (DrawbackId.Length == 0
            || !string.Equals(drawbackId, DrawbackId, StringComparison.Ordinal))
            errors.Add("CharacterSkill drawback requires a stable canonical ID.");
        if (CapabilityId.Length == 0
            || !string.Equals(capabilityId, CapabilityId, StringComparison.Ordinal))
            errors.Add($"CharacterSkill drawback '{DrawbackId}' requires a canonical capability ID.");
        if (DisplayName.Length == 0 || Description.Length == 0)
            errors.Add($"CharacterSkill drawback '{DrawbackId}' requires display text.");
        if (maximumCredit is < 1 or > 2)
            errors.Add($"CharacterSkill drawback '{DrawbackId}' credit must be between one and two units.");
        if (allowedKinds == null || allowedKinds.Count == 0
            || allowedKinds.Distinct().Count() != allowedKinds.Count)
            errors.Add($"CharacterSkill drawback '{DrawbackId}' has invalid allowed kinds.");
        if (allowedTriggers == null || allowedTriggers.Count == 0
            || allowedTriggers.Distinct().Count() != allowedTriggers.Count)
            errors.Add($"CharacterSkill drawback '{DrawbackId}' has invalid allowed triggers.");
        if (domainAffinities == null || domainAffinities.Count == 0
            || domainAffinities.Distinct().Count() != domainAffinities.Count)
            errors.Add($"CharacterSkill drawback '{DrawbackId}' has invalid narrative domains.");
        if (applicationKind == CharacterSkillDrawbackApplicationKind.EquippedStat)
        {
            if (effectDefinition == null)
                errors.Add($"CharacterSkill drawback '{DrawbackId}' requires an effect definition.");
            else
            {
                if ((effectDefinition.AllowedSources & GameplayEffectSourceKind.Status) == 0)
                    errors.Add($"CharacterSkill drawback '{DrawbackId}' effect does not allow Status sources.");
                if (!AcquiredTraitBurdenTargetCatalog.IsHarmful(
                        effectDefinition,
                        BuildResolvedStatValue(MaximumCredit),
                        out string reason))
                    errors.Add($"CharacterSkill drawback '{DrawbackId}' is not harmful: {reason}.");
            }
            if (float.IsNaN(statDeltaPerCredit)
                || float.IsInfinity(statDeltaPerCredit)
                || statDeltaPerCredit <= 0f
                || statDeltaPerCredit * maximumCredit >= 0.5f)
                errors.Add($"CharacterSkill drawback '{DrawbackId}' has an invalid stat delta.");
        }
        else if (effectDefinition != null)
            errors.Add($"Cooldown drawback '{DrawbackId}' cannot carry a stat effect definition.");
        try
        {
            NarrativeFormulaCapabilityDescriptor descriptor = RequireFormulaDescriptor();
            NarrativeFormulaQuantizedRange magnitude = descriptor.RequireRange(
                NarrativeFormulaParameterIds.Magnitude);
            if (magnitude.MinimumUnits != 1
                || magnitude.MaximumUnits != maximumCredit
                || magnitude.QuantumUnits != 1
                || descriptor.BaseCost != 1)
            {
                errors.Add(
                    $"CharacterSkill drawback '{DrawbackId}' must allocate one-to-{maximumCredit} burden units at one credit per unit.");
            }
        }
        catch (Exception exception)
        {
            errors.Add(exception.Message);
        }
        return errors;
    }
}
internal sealed class SkillPolicyDraftB51Reference
{
    private readonly CharacterSkillSystemSettingsSO settings;
    internal SkillPolicyDraftB51Reference(CharacterSkillSystemSettingsSO settings){this.settings=settings;}
    private List<CharacterSkillModuleRule> modules=>(List<CharacterSkillModuleRule>)settings.Modules;
    private NarrativeFormulaStrengthPolicy RequireFormulaPolicy()=>settings.RequireFormulaPolicy();
    private NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptor(CharacterSkillModuleRule module)=>settings.RequireFormulaDescriptor(module);
    private NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptorForValidation(CharacterSkillModuleRule module)=>RequireFormulaDescriptorCore(module,true);
    private static readonly ProfilerMarker Marker=new("CharacterSkills.Catalog.ValidateDraft");
    internal void ValidateCatalog(){using var observation=Marker.Auto();RequireFormulaCatalogCore(true);}
    private NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptorCore(
        CharacterSkillModuleRule module, bool reuseValidation)
    {
        CharacterSkillModuleCapabilityDescriptor capability =
            CharacterSkillModuleCapabilityRegistry.Require(module);
        if (module.formula == null)
        {
            throw new InvalidOperationException(
                $"CharacterSkill module '{module.id ?? string.Empty}' has no formula metadata.");
        }
        NarrativeFormulaCapabilityDescriptor descriptor =
            reuseValidation
                ? module.formula.ToRuntimeForValidation(capability.CapabilityId)
                : module.formula.ToRuntime(capability.CapabilityId);
        if (!string.Equals(descriptor.FormatterId, capability.CapabilityId, StringComparison.Ordinal)
            || !string.Equals(descriptor.ApplicatorId, capability.CapabilityId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"CharacterSkill module '{module.id ?? string.Empty}' formula formatter/applicator must use its registered capability ID.");
        }
        return descriptor;
    }

    private IReadOnlyList<NarrativeFormulaCapabilityDescriptor> RequireFormulaCatalogCore(bool reuseValidation)
    {
        RequireFormulaPolicy();
        CharacterSkillModuleRule[] authored = (modules ?? new List<CharacterSkillModuleRule>())
            .Where(value => value != null).ToArray();
        if (authored.Length == 0
            || authored.Select(value => value.id).Any(string.IsNullOrWhiteSpace)
            || authored.Select(value => value.id).Distinct(StringComparer.Ordinal).Count()
                != authored.Length)
            throw new InvalidOperationException(
                "CharacterSkill formula catalog requires distinct authored module IDs.");
        Func<CharacterSkillModuleRule, NarrativeFormulaCapabilityDescriptor> project = reuseValidation
            ? RequireFormulaDescriptorForValidation
            : RequireFormulaDescriptor;
        NarrativeFormulaCapabilityDescriptor[] descriptors = authored
            .Select(project)
            .ToArray();
        RequireFormulaCapabilityRelations(descriptors);
        return descriptors;
    }

    private static void RequireFormulaCapabilityRelations(
        IReadOnlyList<NarrativeFormulaCapabilityDescriptor> descriptors)
    {
        HashSet<string> capabilityIds = descriptors
            .Select(value => value.CapabilityId)
            .ToHashSet(StringComparer.Ordinal);
        foreach (NarrativeFormulaCapabilityDescriptor descriptor in descriptors)
        {
            foreach (NarrativeFormulaPairSynergyCost pair in descriptor.PairSynergyCosts)
            {
                if (!capabilityIds.Contains(pair.OtherCapabilityId))
                {
                    throw new InvalidOperationException(
                        $"Capability '{descriptor.CapabilityId}' names an unknown pair-synergy capability '{pair.OtherCapabilityId}'.");
                }
            }
            foreach (string forbidden in descriptor.ForbiddenSynergies)
            {
                if (!capabilityIds.Contains(forbidden))
                {
                    throw new InvalidOperationException(
                        $"Capability '{descriptor.CapabilityId}' names an unknown forbidden synergy '{forbidden}'.");
                }
            }
        }
        foreach (NarrativeFormulaCapabilityDescriptor descriptor in descriptors)
        {
            foreach (NarrativeFormulaPairSynergyCost pair in descriptor.PairSynergyCosts)
            {
                NarrativeFormulaCapabilityDescriptor other = descriptors.Single(value =>
                    string.Equals(
                        value.CapabilityId,
                        pair.OtherCapabilityId,
                        StringComparison.Ordinal));
                NarrativeFormulaPairSynergyCost reverse = other.PairSynergyCosts
                    .SingleOrDefault(value => string.Equals(
                        value.OtherCapabilityId,
                        descriptor.CapabilityId,
                        StringComparison.Ordinal));
                if (reverse == null || reverse.Cost != pair.Cost)
                {
                    throw new InvalidOperationException(
                        $"Pair cost '{descriptor.CapabilityId}/{pair.OtherCapabilityId}' is not symmetric.");
                }
            }
            foreach (string forbidden in descriptor.ForbiddenSynergies)
            {
                NarrativeFormulaCapabilityDescriptor other = descriptors.Single(value =>
                    string.Equals(
                        value.CapabilityId,
                        forbidden,
                        StringComparison.Ordinal));
                if (!other.ForbiddenSynergies.Contains(
                        descriptor.CapabilityId,
                        StringComparer.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Forbidden synergy '{descriptor.CapabilityId}/{forbidden}' is not symmetric.");
                }
            }
        }
    }

}
#endif
