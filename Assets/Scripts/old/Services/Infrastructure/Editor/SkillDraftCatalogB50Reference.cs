#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
internal sealed class SkillDraftCatalogB50Reference
{
    private readonly CharacterSkillSystemSettingsSO settings;
    internal SkillDraftCatalogB50Reference(CharacterSkillSystemSettingsSO settings){this.settings=settings;}
    private List<CharacterSkillModuleRule> modules=>(List<CharacterSkillModuleRule>)settings.Modules;
    private NarrativeFormulaStrengthPolicy RequireFormulaPolicy()=>settings.RequireFormulaPolicy();
    public NarrativeFormulaCapabilityDescriptor RequireFormulaDescriptor(
        CharacterSkillModuleRule module)
    {
        CharacterSkillModuleCapabilityDescriptor capability =
            CharacterSkillModuleCapabilityRegistry.Require(module);
        if (module.formula == null)
        {
            throw new InvalidOperationException(
                $"CharacterSkill module '{module.id ?? string.Empty}' has no formula metadata.");
        }
        NarrativeFormulaCapabilityDescriptor descriptor =
            module.formula.ToRuntime(capability.CapabilityId);
        if (!string.Equals(descriptor.FormatterId, capability.CapabilityId, StringComparison.Ordinal)
            || !string.Equals(descriptor.ApplicatorId, capability.CapabilityId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"CharacterSkill module '{module.id ?? string.Empty}' formula formatter/applicator must use its registered capability ID.");
        }
        return descriptor;
    }

    public IReadOnlyList<NarrativeFormulaCapabilityDescriptor> RequireFormulaCatalog()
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
        NarrativeFormulaCapabilityDescriptor[] descriptors = authored
            .Select(RequireFormulaDescriptor)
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
