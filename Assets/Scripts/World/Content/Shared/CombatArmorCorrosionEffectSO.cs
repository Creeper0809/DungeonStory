using System;
using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Combat/Effects/Armor corrosion")]
    public sealed class CombatArmorCorrosionEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount fraction;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO, string> resolveStatus,
            Func<WorldTagSO, string> resolveTag, Func<EnvironmentChannelSO, string> resolveChannel) =>
            CombatEffectDefinition.CorrodeArmor(fraction.Compile());
    }
}
