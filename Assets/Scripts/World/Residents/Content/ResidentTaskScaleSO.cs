using System;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Task Work")]
    public sealed class ResidentTaskScaleSO : ResidentTraitEffectSO
    {
        [SerializeField] private ResidentTaskSO taskDefinition;
        [FormerlySerializedAs("task"), SerializeField, HideInInspector] private int legacyTask;
        [SerializeField, Min(0)] private double factor = 1;

        internal override string Describe() => DescribeRate(taskDefinition ? taskDefinition.Label : "미지정 작업", factor);
        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!taskDefinition || !double.IsFinite(factor) || factor <= 0)
                throw new ArgumentException($"Trait effect '{name}' needs a registered task and a positive finite multiplier.");
            return new TaskScale(context.BindTask(taskDefinition), factor);
        }

        private sealed class TaskScale : ResidentTraitEffect
        {
            private readonly int slot;
            private readonly double factor;
            internal TaskScale(int slot, double factor) { this.slot = slot; this.factor = factor; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScaleWork(slot, factor);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScaleWork(slot, factor);
        }
    }
}
