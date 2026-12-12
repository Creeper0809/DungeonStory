using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Romantic Preference")]
    public sealed class ResidentRomanticPreferenceSO : ResidentTraitEffectSO
    {
        [SerializeField] private RomanticPartners partners = RomanticPartners.SameSex;

        internal override ResidentTraitEffect Compile(in ResidentTraitCompileContext context)
        {
            if (!Enum.IsDefined(typeof(RomanticPartners), partners))
                throw new ArgumentException("Invalid romantic preference on " + name);
            return new Preference(partners);
        }

        internal override string Describe() => partners switch
        {
            RomanticPartners.DifferentSex => "이성에게 연애 감정을 느낍니다.",
            RomanticPartners.SameSex => "동성에게 연애 감정을 느낍니다.",
            RomanticPartners.Either => "동성과 이성 모두에게 연애 감정을 느낍니다.",
            _ => throw new ArgumentOutOfRangeException()
        };

        private sealed class Preference : ResidentTraitEffect
        {
            private readonly RomanticPartners partners;
            internal Preference(RomanticPartners partners) => this.partners = partners;
            internal override bool SupportsLiveCondition => false;
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.DefineRomanticPartners(partners);
        }
    }
}
