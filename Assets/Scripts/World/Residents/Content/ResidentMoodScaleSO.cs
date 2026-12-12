using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Mood & Stress")]
    public sealed class ResidentMoodScaleSO : ResidentTraitEffectSO
    {
        [SerializeField, Range(-1f, 1f)] private double baseMoodOffset;
        [SerializeField, Min(0)] private double distressLossScale = 1;
        [SerializeField, Min(0)] private double breakdownChanceScale = 1;

        internal override string Describe()
        {
            var parts = new List<string>(3);
            if (baseMoodOffset != 0)
            {
                string sign = baseMoodOffset > 0 ? "+" : "";
                parts.Add("기본 기분 " + sign + baseMoodOffset.ToString("G", CultureInfo.InvariantCulture));
            }
            if (distressLossScale != 1)
                parts.Add(DescribeRate("스트레스 기분 손실", distressLossScale));
            if (breakdownChanceScale != 1)
                parts.Add(DescribeRate("정신 붕괴 확률", breakdownChanceScale));
            return parts.Count > 0 ? string.Join(", ", parts) : "기분 변화 없음";
        }

        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!double.IsFinite(baseMoodOffset) || baseMoodOffset < -1 || baseMoodOffset > 1)
                throw new ArgumentException($"Trait effect '{name}' has an out-of-range base mood offset.");
            if (!double.IsFinite(distressLossScale) || distressLossScale < 0)
                throw new ArgumentException($"Trait effect '{name}' needs a non-negative finite distress loss scale.");
            if (!double.IsFinite(breakdownChanceScale) || breakdownChanceScale < 0)
                throw new ArgumentException($"Trait effect '{name}' needs a non-negative finite breakdown chance scale.");
            if (baseMoodOffset == 0 && distressLossScale == 1 && breakdownChanceScale == 1)
                throw new ArgumentException($"Trait effect '{name}' must change base mood, distress loss scale, or breakdown chance scale.");
            return new MoodScale(baseMoodOffset, distressLossScale, breakdownChanceScale);
        }

        private sealed class MoodScale : ResidentTraitEffect
        {
            private readonly double baseMoodOffset;
            private readonly double distressLossScale;
            private readonly double breakdownChanceScale;

            internal MoodScale(double baseMoodOffset, double distressLossScale, double breakdownChanceScale)
            {
                this.baseMoodOffset = baseMoodOffset;
                this.distressLossScale = distressLossScale;
                this.breakdownChanceScale = breakdownChanceScale;
            }

            internal override void Apply(ResidentTraitModifiers modifiers)
            {
                if (baseMoodOffset != 0) modifiers.AddBaseMood(baseMoodOffset);
                if (distressLossScale != 1) modifiers.ScaleDistressLoss(distressLossScale);
                if (breakdownChanceScale != 1) modifiers.ScaleBreakdownChance(breakdownChanceScale);
            }

            internal override void ApplyLive(ResidentTraitLiveDelta delta)
            {
                if (baseMoodOffset != 0) delta.AddBaseMood(baseMoodOffset);
                if (distressLossScale != 1) delta.ScaleDistressLoss(distressLossScale);
                if (breakdownChanceScale != 1) delta.ScaleBreakdownChance(breakdownChanceScale);
            }
        }
    }
}
