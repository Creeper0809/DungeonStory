using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Performance Scale")]
    public sealed class ResidentPerformanceScaleSO : ResidentTraitEffectSO
    {
        [SerializeField] private PerformanceReferenceSO formula;
        [SerializeField, Min(0)] private double factor = 1;

        internal override string Describe()
        {
            if (!formula) return DescribeRate("미지정 능력", factor);
            return DescribeRate(formula is CharacterPerformanceSO performance ? performance.DisplayName : formula.name, factor);
        }

        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!formula)
                throw new ArgumentException($"Trait effect '{name}' needs a performance formula.");
            string formulaId = ResidentRoutineSO.BindPerformance(formula, context.HasPerformance, name);
            if (!double.IsFinite(factor) || factor <= 0)
                throw new ArgumentException($"Trait effect '{name}' needs a positive finite multiplier.");
            return new PerformanceScale(formulaId, factor);
        }

        private sealed class PerformanceScale : ResidentTraitEffect
        {
            private readonly string formulaId;
            private readonly double factor;
            internal PerformanceScale(string formulaId, double factor)
            { this.formulaId = formulaId; this.factor = factor; }

            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScalePerformance(formulaId, factor);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScalePerformance(formulaId, factor);
        }
    }
}
