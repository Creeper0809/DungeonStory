using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    internal readonly struct ResidentTraitCompileContext
    {
        internal readonly Dictionary<ResidentNeedSO, int> NeedSlots;
        internal readonly Func<ResidentTaskSO, int> BindTask;
        internal readonly Predicate<PerformanceReferenceSO> HasPerformance;
        internal readonly Func<EnvironmentChannelSO, EnvironmentChannelDefinition> FindChannel;
        internal readonly Predicate<ResidentTraitSO> HasTrait;

        internal ResidentTraitCompileContext(Dictionary<ResidentNeedSO, int> needSlots, Func<ResidentTaskSO, int> bindTask,
            Predicate<PerformanceReferenceSO> hasPerformance, Func<EnvironmentChannelSO, EnvironmentChannelDefinition> findChannel,
            Predicate<ResidentTraitSO> hasTrait)
        {
            NeedSlots = needSlots;
            BindTask = bindTask;
            HasPerformance = hasPerformance;
            FindChannel = findChannel;
            HasTrait = hasTrait;
        }
    }

    public abstract class ResidentTraitEffectSO : ScriptableObject
    {
        [Tooltip("Power budget weight for this effect (+ for advantages, - for drawbacks/tradeoffs).")]
        [SerializeField] private float powerValue;

        public double PowerValue => powerValue;

        internal void ValidatePower(string owner)
        {
            if (!float.IsFinite(powerValue))
                throw new ArgumentException($"Trait effect '{name}' on '{owner}' has a non-finite power value.");
        }

        internal abstract ResidentTraitEffect Compile(in ResidentTraitCompileContext context);
        internal abstract string Describe();
        private protected static string DescribeRate(string label, double factor) =>
            label + " ×" + factor.ToString("G", System.Globalization.CultureInfo.InvariantCulture);
    }

    public abstract class ResidentNeedScaleSO : ResidentTraitEffectSO
    {
        [SerializeField] private ResidentNeedSO need;
        [SerializeField, Min(0)] private double factor = 1;

        internal abstract string RateLabel { get; }
        internal sealed override string Describe() => DescribeRate((need ? need.DisplayName : "미지정 욕구") + " " + RateLabel, factor);
        internal sealed override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!need || !context.NeedSlots.TryGetValue(need, out int slot))
                throw new ArgumentException($"Trait effect '{name}' needs a registered resident need ({need?.name}).");
            if (!double.IsFinite(factor) || factor <= 0)
                throw new ArgumentException($"Trait effect '{name}' needs a positive finite multiplier.");
            return CreateEffect(slot, factor);
        }

        internal abstract ResidentTraitEffect CreateEffect(int slot, double multiplier);
    }
}
