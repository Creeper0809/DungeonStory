using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Conditions/Has Trait")]
    public sealed class TraitPresenceConditionSO : ResidentTraitConditionSO
    {
        [SerializeField] private ResidentTraitSO requiredTrait;
        [SerializeField] private bool invert;

        internal override string Describe()
        {
            string target = requiredTrait ? requiredTrait.DisplayLabel : "미지정 특성";
            return invert ? $"'{target}' 미보유 시" : $"'{target}' 보유 시";
        }

        internal override Predicate<ResidentTraitModifiers> Compile(in ResidentTraitCompileContext context)
        {
            if (!requiredTrait || context.HasTrait == null || !context.HasTrait(requiredTrait))
                throw new ArgumentException($"Trait condition '{name}' needs a registered resident trait ({requiredTrait?.name}).");
            string targetId = requiredTrait.Id;
            bool requireAbsent = invert;
            return modifiers => requireAbsent ? !modifiers.HasTrait(targetId) : modifiers.HasTrait(targetId);
        }
    }
}
