using System;
using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Combat/Effects/Extinguish burn")]
    public sealed class CombatExtinguishEffectSO : CombatEffectSO
    {
        [SerializeField, Min(0)] private double constant = 1, perEvent, perConsumed;

        public override CombatEffectDefinition Compile(Func<CombatStatusSO, string> resolveStatus,
            Func<WorldTagSO, string> resolveTag, Func<EnvironmentChannelSO, string> resolveChannel) =>
            CombatEffectDefinition.Extinguish(new(constant, perEvent, perConsumed));
    }
}
