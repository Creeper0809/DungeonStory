using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public enum RuneCategory { Action, Buff, Structural }
    public enum RuneTier { Common, Rare, Legendary }
    public enum CircuitHostKind { Trap, Weapon, Character }
    public enum CharacterTriggerSlot { None, OnHit, MoveWork, NearDeath }
    public enum RuneDamageSource { Hostile, Friendly, Backlash, Environment }
    public enum RunePreTriggerEffect
    {
        None, InvertAllegianceToAlly, RoomWideSensor, Accumulate, Delay, StealthFromSappers
    }

    public enum RunePostTriggerEffect
    {
        Spray, Vaporize, Launch, Explode, Shockwave, Ignite, Shock, Freeze,
        Coating, Immunity, FriendFoe, Haste, Leech, Cloak, Shell, Frenzy,
        Relay, DoubleMix, RoomResonance, BioSiphon, AbsorbConvert, AccumulateCompress,
        MultiSplit, UnstableAmplify, NonLethalStun, Delay, Conservation, Chain, Bounce, Burst
    }

    internal static class RuneRules
    {
        internal static string Key(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value != value.Trim())
                throw new ArgumentException("Missing or malformed rune identifier or name.");
            return value;
        }

        internal static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);

        internal static double Number(double n, double max = double.MaxValue)
        {
            if (!Finite(n) || n < 0 || n > max) throw new ArgumentOutOfRangeException(nameof(n));
            return n;
        }

        internal static IReadOnlyList<string> Strings(IEnumerable<string> input, bool unique = true)
        {
            var result = new List<string>();
            if (input != null)
                foreach (string s in input)
                {
                    if (unique && result.Contains(s)) throw new ArgumentException("Duplicate tag " + s);
                    result.Add(Key(s));
                }
            return result.AsReadOnly();
        }

        internal static bool Overlap(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if (a[i] == b[j]) return true;
            return false;
        }

        internal static bool Fail(string message, out string reason)
        {
            reason = message;
            return false;
        }
    }

    public sealed class RuneDefinition
    {
        public string Id { get; }
        public string DisplayName { get; }
        public RuneCategory Category { get; }
        public RuneTier Tier { get; }
        public RunePreTriggerEffect PreTriggerEffect { get; }
        public RunePostTriggerEffect PostTriggerEffect { get; }
        public bool AcceptsMaterialItem { get; }
        public IReadOnlyList<string> RequiredMaterialTags { get; }
        public int BaseMaterialUnits { get; }
        public double OutputCost { get; }
        public long MassBudgetGrams { get; }
        public double CooldownMultiplier { get; }
        public double InstabilityContribution { get; }
        public double PowerMultiplier { get; }
        public double RangeMultiplier { get; }
        public string StatusKeyword { get; }
        public IReadOnlyList<string> CatalystTags { get; }
        public int Accumulations { get; }
        public int SplitCount { get; }
        public double DelaySeconds { get; }
        public double CostMultiplier { get; }
        public double HealthCost { get; }
        public double FearCost { get; }
        public bool MaterialOptional { get; }
        public int ChainTargets { get; }
        public int BounceCount { get; }
        public int BurstCount { get; }
        public double BurstIntervalSeconds { get; }

        public bool MatchesPreferredMaterial(MaterialItemDescriptor item) =>
            item != null && (RequiredMaterialTags.Count == 0 || RuneRules.Overlap(RequiredMaterialTags, item.Tags));

        public RuneDefinition(string id, string displayName, RuneCategory category, RuneTier tier,
            RunePostTriggerEffect postTriggerEffect, RunePreTriggerEffect preTriggerEffect = RunePreTriggerEffect.None,
            bool acceptsMaterialItem = false, IEnumerable<string> requiredMaterialTags = null,
            int? baseMaterialUnits = null, double outputCost = 0, long massBudgetGrams = 0,
            double cooldownMultiplier = 1, double? instabilityContribution = null,
            double? powerMultiplier = null, double? rangeMultiplier = null, string statusKeyword = null,
            IEnumerable<string> catalystTags = null, int accumulations = 3, int splitCount = 2,
            double delaySeconds = 0.5, double costMultiplier = 0.5, double healthCost = 1,
            double fearCost = 1, bool materialOptional = false, int chainTargets = 3, int bounceCount = 3,
            int burstCount = 3, double burstIntervalSeconds = 0.15)
        {
            Id = RuneRules.Key(id);
            DisplayName = RuneRules.Key(displayName);
            RequiredMaterialTags = RuneRules.Strings(requiredMaterialTags);
            CatalystTags = RuneRules.Strings(catalystTags);
            BaseMaterialUnits = baseMaterialUnits ?? (acceptsMaterialItem ? 1 : 0);
            var expected = postTriggerEffect <= RunePostTriggerEffect.Freeze ? RuneCategory.Action :
                postTriggerEffect <= RunePostTriggerEffect.Frenzy ? RuneCategory.Buff : RuneCategory.Structural;
            if (!Enum.IsDefined(typeof(RuneTier), tier) || !Enum.IsDefined(typeof(RunePreTriggerEffect), preTriggerEffect)
                || !Enum.IsDefined(typeof(RunePostTriggerEffect), postTriggerEffect) || expected != category
                || BaseMaterialUnits < 0 || massBudgetGrams < 0 || accumulations < 2 || splitCount < 2 || splitCount > 3
                || chainTargets < 1 || chainTargets > 8 || bounceCount < 1 || bounceCount > 8
                || burstCount < 2 || burstCount > 6 || !RuneRules.Finite(burstIntervalSeconds) || burstIntervalSeconds <= 0
                || (!acceptsMaterialItem && (BaseMaterialUnits != 0 || RequiredMaterialTags.Count > 0 || materialOptional))
                || (acceptsMaterialItem && (category == RuneCategory.Structural || postTriggerEffect == RunePostTriggerEffect.FriendFoe))
                || (postTriggerEffect == RunePostTriggerEffect.BioSiphon && healthCost == 0 && fearCost == 0))
                throw new ArgumentException("Invalid rune definition " + id);
            Category = category;
            Tier = tier;
            PreTriggerEffect = preTriggerEffect;
            PostTriggerEffect = postTriggerEffect;
            AcceptsMaterialItem = acceptsMaterialItem;
            MaterialOptional = materialOptional;
            OutputCost = RuneRules.Number(outputCost);
            MassBudgetGrams = massBudgetGrams;
            CooldownMultiplier = RuneRules.Number(cooldownMultiplier);
            bool amplify = postTriggerEffect == RunePostTriggerEffect.UnstableAmplify;
            bool siphon = postTriggerEffect == RunePostTriggerEffect.BioSiphon;
            InstabilityContribution = RuneRules.Number(instabilityContribution ?? (amplify || siphon ? 0.25 : 0));
            PowerMultiplier = RuneRules.Number(powerMultiplier ?? (amplify || siphon ? 2 : 1));
            RangeMultiplier = RuneRules.Number(rangeMultiplier ?? (amplify ? 2 : 1));
            StatusKeyword = string.IsNullOrEmpty(statusKeyword) ? null : RuneRules.Key(statusKeyword);
            Accumulations = accumulations;
            SplitCount = splitCount;
            DelaySeconds = RuneRules.Number(delaySeconds);
            CostMultiplier = RuneRules.Number(costMultiplier, 1);
            HealthCost = RuneRules.Number(healthCost);
            FearCost = RuneRules.Number(fearCost);
            ChainTargets = chainTargets;
            BounceCount = bounceCount;
            BurstCount = burstCount;
            BurstIntervalSeconds = burstIntervalSeconds;
        }
    }

    public sealed class MaterialItemDescriptor
    {
        public string ItemId { get; }
        public string DisplayName { get; }
        public long UnitMassGrams { get; }
        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<string> ReactivePairTags { get; }
        public double InstabilityBonus { get; }
        public string PrimaryKeyword { get; }
        public double BonusPower { get; }
        public bool IsNonLethal { get; }
        public bool IsFluid { get; }

        public MaterialItemDescriptor(string itemId, string displayName, long unitMassGrams,
            IEnumerable<string> tags = null, IEnumerable<string> reactivePairTags = null,
            double instabilityBonus = 0.25, string primaryKeyword = null, double bonusPower = 0,
            bool isNonLethal = false, bool isFluid = false)
        {
            ItemId = RuneRules.Key(itemId);
            DisplayName = RuneRules.Key(displayName);
            if (unitMassGrams < 0) throw new ArgumentOutOfRangeException(nameof(unitMassGrams));
            UnitMassGrams = unitMassGrams;
            Tags = RuneRules.Strings(tags);
            ReactivePairTags = RuneRules.Strings(reactivePairTags);
            InstabilityBonus = RuneRules.Number(instabilityBonus);
            PrimaryKeyword = string.IsNullOrEmpty(primaryKeyword) ? null : RuneRules.Key(primaryKeyword);
            BonusPower = RuneRules.Number(bonusPower);
            IsNonLethal = isNonLethal;
            IsFluid = isFluid;
        }
    }
}
