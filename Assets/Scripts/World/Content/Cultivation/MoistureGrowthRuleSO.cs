using System;
using DungeonStory.World.Cultivation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Cultivation/Moisture Growth Rule")]
    public sealed class MoistureGrowthRuleSO : CropGrowthRuleSO
    {
        [SerializeField] private double minimum, optimum = .5;
        [SerializeField] private CropGrowthEffect effect;
        [SerializeField] private bool invert;
        [SerializeField] private double strength = 1;
        internal override CropGrowthRule Compile(Func<EnvironmentChannelSO, string> requireChannel) => new MoistureGrowthRule(minimum, optimum, effect, invert, strength);
    }
}
