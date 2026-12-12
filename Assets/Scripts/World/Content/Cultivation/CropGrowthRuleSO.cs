using System;
using DungeonStory.World.Cultivation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class CropGrowthRuleSO : ScriptableObject
    {
        internal abstract CropGrowthRule Compile(Func<EnvironmentChannelSO, string> requireChannel);
    }
}
