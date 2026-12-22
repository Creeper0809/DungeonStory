using System;
using System.Globalization;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Personality Bias")]
    public sealed class ResidentPersonalityBiasTraitSO : ResidentTraitEffectSO
    {
        [SerializeField] private ResidentPersonalityAxisSO axis;
        [SerializeField, Range(-1f, 1f)] private double delta = .25;

        internal string AxisId => axis.Id;

        internal override string Describe()
        {
            string axisLabel = axis ? axis.DisplayName : "미지정 성향";
            string sign = delta > 0 ? "+" : "";
            string pole = axis ? (delta > 0 ? axis.PositiveLabel : axis.NegativeLabel) : string.Empty;
            string text = axisLabel + " " + sign + delta.ToString("G", CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(pole) ? text : text + " (" + pole + ")";
        }

        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!axis)
                throw new ArgumentException($"Trait effect '{name}' needs a personality axis.");
            if (!double.IsFinite(delta) || delta < -1 || delta > 1 || delta == 0)
                throw new ArgumentException($"Trait effect '{name}' needs a non-zero finite delta in [-1, 1].");
            return new PersonalityBias(axis.Id, delta);
        }

        private sealed class PersonalityBias : ResidentTraitEffect
        {
            private readonly string axisId;
            private readonly double delta;
            internal PersonalityBias(string axisId, double delta) { this.axisId = axisId; this.delta = delta; }

            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.AddPersonalityBias(axisId, delta);
            internal override void ApplyLive(ResidentTraitLiveDelta deltaTarget) => deltaTarget.AddPersonalityBias(axisId, delta);
        }
    }
}
