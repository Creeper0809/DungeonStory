using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    public abstract class CombatConditionSO : ScriptableObject
    {
        public abstract CombatCondition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel);
    }
}
