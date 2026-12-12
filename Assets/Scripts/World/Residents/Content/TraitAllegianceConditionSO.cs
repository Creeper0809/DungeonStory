using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Conditions/Allegiance")]
    public sealed class TraitAllegianceConditionSO : ResidentTraitConditionSO
    {
        [SerializeField] private CharacterAllegiance allegiance;
        internal override string Describe() => allegiance switch
        {
            CharacterAllegiance.Ally => "아군",
            CharacterAllegiance.Neutral => "중립",
            CharacterAllegiance.Hostile => "적대",
            _ => throw new ArgumentException($"Invalid allegiance on {name}.")
        };

        internal override Predicate<ResidentTraitModifiers> Compile(in ResidentTraitCompileContext context)
        {
            if (!Enum.IsDefined(typeof(CharacterAllegiance), allegiance))
                throw new ArgumentException($"Invalid allegiance on trait condition '{name}'.");
            var expected = allegiance;
            return modifiers => modifiers.Allegiance == expected;
        }
    }
}
