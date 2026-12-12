using System;
using System.Collections.Generic;

// A bounded proof for a pure constructor, owned by one formula definition.
// Mutable authoring lists/items are copied as values, never retained as keys.
internal sealed class CharacterSkillFormulaValidationSnapshot
{
    internal const int MaximumEntries = 128;
    internal const int MaximumCharacters = 8192;
    private readonly string capabilityId, formatterId, applicatorId;
    private readonly int baseCost, frequency, guaranteed, area, multiEffect, affinityBits;
    private readonly string[] applied, affinity, conflicts, forbidden;
    private readonly Axis[] axes;
    private readonly Synergy[] synergies;
    internal NarrativeFormulaCapabilityDescriptor Descriptor { get; }

    private CharacterSkillFormulaValidationSnapshot(CharacterSkillCapabilityFormulaDefinition source,
        string id, NarrativeFormulaCapabilityDescriptor descriptor)
    {
        capabilityId = id; formatterId = source.formatterId; applicatorId = source.applicatorId;
        baseCost = source.baseCost; frequency = source.triggerFrequencyCostPerUnit;
        guaranteed = source.guaranteedProcCost; area = source.areaCostPerExtraTarget;
        multiEffect = source.multiEffectCostPerExtraEffect; affinityBits = BitConverter.SingleToInt32Bits(source.narrativeAffinity);
        applied = source.appliedParameterIds.ToArray(); affinity = source.affinityKeys.ToArray();
        conflicts = source.conflictGroups.ToArray(); forbidden = source.forbiddenSynergies.ToArray();
        axes = new Axis[source.parameterRanges.Count];
        for (int i = 0; i < axes.Length; i++) axes[i] = new Axis(source.parameterRanges[i]);
        synergies = new Synergy[source.pairSynergyCosts.Count];
        for (int i = 0; i < synergies.Length; i++) synergies[i] = new Synergy(source.pairSynergyCosts[i]);
        Descriptor = descriptor;
    }

    // Called only after the original constructor and self-mirror checks pass.
    // Cache eligibility does not restrict which definitions are accepted.
    internal static CharacterSkillFormulaValidationSnapshot CreateIfWithinBudget(
        CharacterSkillCapabilityFormulaDefinition source, string id, NarrativeFormulaCapabilityDescriptor descriptor)
    {
        long entries = (long)source.appliedParameterIds.Count + source.affinityKeys.Count
            + source.conflictGroups.Count + source.forbiddenSynergies.Count
            + source.parameterRanges.Count + source.pairSynergyCosts.Count;
        if (entries > MaximumEntries) return null;
        long characters = (long)id.Length + source.formatterId.Length + source.applicatorId.Length;
        if (characters > MaximumCharacters) return null;
        if (!Count(source.appliedParameterIds) || !Count(source.affinityKeys)
            || !Count(source.conflictGroups) || !Count(source.forbiddenSynergies)) return null;
        foreach (var range in source.parameterRanges)
        { characters += range.parameterId.Length; if (characters > MaximumCharacters) return null; }
        foreach (var synergy in source.pairSynergyCosts)
        { characters += synergy.otherCapabilityId.Length; if (characters > MaximumCharacters) return null; }
        return new CharacterSkillFormulaValidationSnapshot(source, id, descriptor);

        bool Count(List<string> values)
        {
            foreach (string value in values)
            { characters += value.Length; if (characters > MaximumCharacters) return false; }
            return true;
        }
    }

    internal bool Matches(CharacterSkillCapabilityFormulaDefinition source, string id)
    {
        if (!string.Equals(capabilityId, id, StringComparison.Ordinal)
            || !string.Equals(formatterId, source.formatterId, StringComparison.Ordinal)
            || !string.Equals(applicatorId, source.applicatorId, StringComparison.Ordinal)
            || baseCost != source.baseCost || frequency != source.triggerFrequencyCostPerUnit
            || guaranteed != source.guaranteedProcCost || area != source.areaCostPerExtraTarget
            || multiEffect != source.multiEffectCostPerExtraEffect
            || affinityBits != BitConverter.SingleToInt32Bits(source.narrativeAffinity)
            || !Match(applied, source.appliedParameterIds) || !Match(affinity, source.affinityKeys)
            || !Match(conflicts, source.conflictGroups) || !Match(forbidden, source.forbiddenSynergies)
            || source.parameterRanges == null || axes.Length != source.parameterRanges.Count
            || source.pairSynergyCosts == null || synergies.Length != source.pairSynergyCosts.Count) return false;
        for (int i = 0; i < axes.Length; i++) if (!axes[i].Matches(source.parameterRanges[i])) return false;
        for (int i = 0; i < synergies.Length; i++) if (!synergies[i].Matches(source.pairSynergyCosts[i])) return false;
        return true;
    }

    private static bool Match(string[] previous, List<string> current)
    {
        if (current == null || previous.Length != current.Count) return false;
        for (int i = 0; i < previous.Length; i++)
            if (!string.Equals(previous[i], current[i], StringComparison.Ordinal)) return false;
        return true;
    }
    private readonly struct Axis
    {
        private readonly string id;
        private readonly long minimum, maximum, quantum;
        private readonly int decimals, cost;
        internal Axis(CharacterSkillFormulaAxisDefinition source)
        { id = source.parameterId; minimum = source.minimumUnits; maximum = source.maximumUnits;
            quantum = source.quantumUnits; decimals = source.decimalPlaces; cost = source.costPerQuantum; }
        internal bool Matches(CharacterSkillFormulaAxisDefinition source) => source != null
            && string.Equals(id, source.parameterId, StringComparison.Ordinal)
            && minimum == source.minimumUnits && maximum == source.maximumUnits && quantum == source.quantumUnits
            && decimals == source.decimalPlaces && cost == source.costPerQuantum;
    }
    private readonly struct Synergy
    {
        private readonly string id; private readonly int cost;
        internal Synergy(CharacterSkillPairSynergyCostDefinition source)
        { id = source.otherCapabilityId; cost = source.cost; }
        internal bool Matches(CharacterSkillPairSynergyCostDefinition source) => source != null
            && string.Equals(id, source.otherCapabilityId, StringComparison.Ordinal) && cost == source.cost;
    }
}
