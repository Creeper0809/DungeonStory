using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    public abstract class CombatEffectSO : ScriptableObject
    {
        public abstract CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel);
        [Serializable] protected struct Amount
        {
            [SerializeField] private double constant, eventScale, consumedScale;
            internal CombatEffectAmount Compile()=>new(constant,eventScale,consumedScale);
        }
    }
}
