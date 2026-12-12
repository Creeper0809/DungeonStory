using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class ResidentTraitConditionSO : ScriptableObject
    {
        [Tooltip("Multiplier applied to effect power values gated by this condition (1 = always on, <1 = conditional discount).")]
        [SerializeField, Min(0f)] private float powerScale = 1f;

        public double PowerScale => powerScale;

        internal void ValidatePower(string owner)
        {
            if (!float.IsFinite(powerScale) || powerScale < 0f)
                throw new ArgumentException($"Trait condition '{name}' on '{owner}' needs a non-negative finite powerScale.");
        }

        internal virtual bool IsLive => false;
        internal virtual Predicate<ResidentTraitModifiers> Compile(in ResidentTraitCompileContext context) =>
            throw new InvalidOperationException($"Trait condition '{name}' does not support static compilation.");
        internal virtual ResidentTraitLiveCondition CompileLive(in ResidentTraitCompileContext context) =>
            throw new InvalidOperationException($"Trait condition '{name}' does not support live compilation.");
        internal abstract string Describe();
    }
}
